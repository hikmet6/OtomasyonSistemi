using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Notifications;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Receiving;

/// <summary>
/// Mal kabul (T2-01): a receipt is opened at a location from a supplier, its lines are entered and counted in base units,
/// and nothing touches the stock until the control is finished (K4). Every write needs İşlem access at the receipt's
/// location; the permission of each step is the endpoint's (K14), the cancel's is checked here.
/// </summary>
internal sealed partial class ReceiptService(
    InventoryDbContext db,
    IStockPosting posting,
    IProductCatalog catalog,
    IPartyDirectory parties,
    IBranchDirectory branches,
    ICompanyDirectory company,
    IUserDirectory users,
    BinAccess access,
    ICurrentUser user,
    StockOperations operations,
    Putaway.PutawayQueries putaway,
    NotificationWriter notifications,
    TimeProvider clock)
{
    private const string PrimaryKey = "PK_GoodsReceipts";

    /// <summary>
    /// Opens a receipt: its id from the key (the form sent again answers with the same receipt; another location is a key
    /// reused), a location the caller operates at, an active supplier, the arrival day (today when empty, never ahead).
    /// </summary>
    public async Task<(ReceiptDetail? Value, OperationProblem? Problem, bool Created)> OpenAsync(OpenReceiptRequest request, CancellationToken cancellationToken)
    {
        if (FormRules.CheckKey(request.IdempotencyKey) is { } wrongKey)
        {
            return (null, wrongKey, false);
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var id = ReceiptRules.IdFor(companyId, request.IdempotencyKey!);
        if (await ReplayAsync(id, request.BranchId, cancellationToken) is { } replayed)
        {
            return replayed;
        }

        if (!await branches.ExistsAsync(request.BranchId, cancellationToken))
        {
            return (null, new OperationProblem(StatusCodes.Status404NotFound, "Lokasyon bulunamadı.", "branchId"), false);
        }

        if (!await access.CanOperateAsync(request.BranchId, cancellationToken))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, ReceiptRules.NoOperateMessage), false);
        }

        var (header, invalid) = await CheckHeaderAsync(request.SupplierId, request.ArrivalDate, request.ExternalNo, request.Note, cancellationToken);
        if (invalid is not null)
        {
            return (null, invalid, false);
        }

        // NO CACHE keeps restarts from skipping codes; the same key racing still burns one number.
        var code = await db.NextReceiptCodeAsync(cancellationToken);
        try
        {
            var refused = await StepRetry.RunAsync<OperationProblem?>(db, async () =>
            {
                db.GoodsReceipts.Add(new GoodsReceipt
                {
                    Id = id,
                    CompanyId = companyId,
                    Code = code,
                    BranchId = request.BranchId,
                    SupplierId = header!.SupplierId,
                    ArrivalDate = header.ArrivalDate,
                    ExternalNo = header.ExternalNo,
                    Note = header.Note,
                    Status = ReceiptStatus.AwaitingControl,
                });
                await db.SaveChangesAsync(cancellationToken);
                return null;
            }, Busy, cancellationToken);
            if (refused is not null)
            {
                return (null, refused, false);
            }
        }
        catch (DbUpdateException exception) when (ApiProblems.IsUniqueViolation(exception, PrimaryKey))
        {
            db.ChangeTracker.Clear();
            return await ReplayAsync(id, request.BranchId, cancellationToken)
                ?? (null, new OperationProblem(StatusCodes.Status409Conflict, StockPosting.KeyReusedMessage, "idempotencyKey"), false);
        }

        return (await DetailOfAsync(id, cancellationToken), null, true);
    }

    /// <summary>
    /// Changes the header of a receipt that waits for its control: supplier, arrival day, document number, note. The form
    /// sends all four, so one read before another change is a conflict (review T2-01 fix round N-1).
    /// </summary>
    public async Task<(ReceiptDetail? Value, OperationProblem? Problem)> ChangeAsync(Guid id, ChangeReceiptRequest request, CancellationToken cancellationToken)
    {
        var (receipt, problem) = await OperableAsync(id, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        if (receipt!.Status != ReceiptStatus.AwaitingControl)
        {
            return (null, HeaderNotAwaiting);
        }

        if (ReceiptRules.ParseVersion(request.Version) is not { } version || !version.AsSpan().SequenceEqual(receipt.RowVersion))
        {
            return (null, HeaderStale);
        }

        var (header, invalid) = await CheckHeaderAsync(request.SupplierId, request.ArrivalDate, request.ExternalNo, request.Note, cancellationToken);
        if (invalid is not null)
        {
            return (null, invalid);
        }

        var changed = await StepRetry.RunAsync<int?>(db, async () =>
            await db.GoodsReceipts.Where(r => r.Id == id && r.Status == ReceiptStatus.AwaitingControl && r.RowVersion == version).ExecuteUpdateAsync(
                set => set
                    .SetProperty(r => r.SupplierId, header!.SupplierId)
                    .SetProperty(r => r.ArrivalDate, header.ArrivalDate)
                    .SetProperty(r => r.ExternalNo, header.ExternalNo)
                    .SetProperty(r => r.Note, header.Note)
                    .SetProperty(r => r.UpdatedAt, clock.GetUtcNow())
                    .SetProperty(r => r.UpdatedBy, user.UserId),
                cancellationToken), null, cancellationToken);
        if (changed is null)
        {
            return (null, Busy);
        }

        if (changed == 1)
        {
            return (await DetailOfAsync(id, cancellationToken), null);
        }

        // Changed, controlled or cancelled between the read above and this write.
        return await db.GoodsReceipts.AsNoTracking().AnyAsync(r => r.Id == id && r.Status == ReceiptStatus.AwaitingControl, cancellationToken)
            ? (null, HeaderStale)
            : (null, HeaderNotAwaiting);
    }

    /// <summary>
    /// Cancels a receipt with a reason of the reversal list. One that waits for its control is cancelled with the Kabul et
    /// permission and writes nothing else; a controlled one is the person in charge's (<see cref="CancelControlledAsync"/>).
    /// </summary>
    public async Task<(ReceiptDetail? Value, OperationProblem? Problem)> CancelAsync(Guid id, CancelReceiptRequest request, CancellationToken cancellationToken)
    {
        var (receipt, problem) = await OperableAsync(id, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        if (receipt!.Status == ReceiptStatus.Cancelled)
        {
            return (null, AlreadyCancelled);
        }

        if (receipt.Status != ReceiptStatus.AwaitingControl)
        {
            return await CancelControlledAsync(receipt, request, cancellationToken);
        }

        if (!await operations.MayAsync(InventoryPermissions.ReceivingPerform))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, ReceiptRules.NoOperateMessage));
        }

        var (reason, invalid) = await ReasonAsync(request, ReceiptRules.ReasonRequiredMessage, cancellationToken);
        if (invalid is not null)
        {
            return (null, invalid);
        }

        var cancelled = await StepRetry.RunAsync<int?>(db, async () =>
            await db.GoodsReceipts.Where(r => r.Id == id && r.Status == ReceiptStatus.AwaitingControl).ExecuteUpdateAsync(
                set => set
                    .SetProperty(r => r.Status, ReceiptStatus.Cancelled)
                    .SetProperty(r => r.CancelledAt, clock.GetUtcNow())
                    .SetProperty(r => r.CancelledBy, user.UserId)
                    .SetProperty(r => r.CancelReason, reason)
                    .SetProperty(r => r.UpdatedAt, clock.GetUtcNow())
                    .SetProperty(r => r.UpdatedBy, user.UserId),
                cancellationToken), null, cancellationToken);
        if (cancelled is null)
        {
            return (null, Busy);
        }

        if (cancelled == 1)
        {
            return (await DetailOfAsync(id, cancellationToken), null);
        }

        // Cancelled by another send since it was read above: said as to one sent later. Or its control was finished.
        return await db.GoodsReceipts.AsNoTracking().AnyAsync(r => r.Id == id && r.Status == ReceiptStatus.Cancelled, cancellationToken)
            ? (null, AlreadyCancelled)
            : (null, NotAwaiting);
    }

    /// <summary>The reason text of a reversal-list reason and its note ("Yanlış girildi: çift açıldı").</summary>
    private async Task<(string? Text, OperationProblem? Problem)> ReasonAsync(
        CancelReceiptRequest request, string requiredMessage, CancellationToken cancellationToken)
    {
        if (request.ReasonId is not { } reasonId)
        {
            return (null, OperationProblem.Invalid("reasonId", requiredMessage));
        }

        var reason = await db.StockReasons.AsNoTracking()
            .SingleOrDefaultAsync(r => r.Id == reasonId && r.IsActive && r.Scope == StockReasonScope.Reversal, cancellationToken);
        if (reason is null)
        {
            return (null, OperationProblem.Invalid("reasonId", StockOperations.ReasonNotFoundMessage));
        }

        if (StockReasonRules.CheckNote(reason.RequiresNote, reason.Name, request.Note) is { } note)
        {
            return (null, OperationProblem.Invalid(note));
        }

        var text = StockReasonRules.Text(reason.Name, request.Note);
        return text.Length > MovementRules.ReasonLength
            ? (null, OperationProblem.Invalid("note", $"Gerekçe en çok {MovementRules.ReasonLength} karakter olabilir."))
            : (text, null);
    }

    private sealed record CheckedHeader(Guid SupplierId, DateOnly ArrivalDate, string? ExternalNo, string? Note);

    /// <summary>An active supplier, an arrival day not ahead, the document number and note within their lengths.</summary>
    private async Task<(CheckedHeader? Value, OperationProblem? Problem)> CheckHeaderAsync(
        Guid? supplierId, DateOnly? arrivalDate, string? externalNo, string? note, CancellationToken cancellationToken)
    {
        if (supplierId is not { } supplier)
        {
            return (null, OperationProblem.Invalid("supplierId", ReceiptRules.SupplierRequiredMessage));
        }

        if (!PartyRules.IsActiveSupplier(await parties.FindAsync(supplier, cancellationToken)))
        {
            return (null, OperationProblem.Invalid("supplierId", PartyRules.SupplierMessage));
        }

        var today = IstanbulDate.Today(clock);
        var arrival = arrivalDate ?? today;
        if (arrival > today)
        {
            return (null, OperationProblem.Invalid("arrivalDate", ReceiptRules.ArrivalAheadMessage));
        }

        var number = string.IsNullOrWhiteSpace(externalNo) ? null : externalNo.Trim();
        if (number?.Length > ReceiptLimits.ExternalNoLength)
        {
            return (null, OperationProblem.Invalid("externalNo", $"Belge numarası en çok {ReceiptLimits.ExternalNoLength} karakter olabilir."));
        }

        var text = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (text?.Length > ReceiptLimits.NoteLength)
        {
            return (null, OperationProblem.Invalid("note", $"Not en çok {ReceiptLimits.NoteLength} karakter olabilir."));
        }

        return (new CheckedHeader(supplier, arrival, number, text), null);
    }

    /// <summary>The receipt this key opened, if any: the same location answers with it (200), another is a key reused (409).</summary>
    private async Task<(ReceiptDetail?, OperationProblem?, bool)?> ReplayAsync(Guid id, Guid branchId, CancellationToken cancellationToken)
    {
        var existing = await db.GoodsReceipts.AsNoTracking().Where(r => r.Id == id).Select(r => (Guid?)r.BranchId).SingleOrDefaultAsync(cancellationToken);
        if (existing is not { } at)
        {
            return null;
        }

        if (at != branchId)
        {
            return (null, new OperationProblem(StatusCodes.Status409Conflict, StockPosting.KeyReusedMessage, "idempotencyKey"), false);
        }

        return !await access.CanViewAsync(at, cancellationToken)
            ? (null, new OperationProblem(StatusCodes.Status403Forbidden, ReceiptRules.NoAccessMessage), false)
            : (await DetailOfAsync(id, cancellationToken), null, false);
    }

    /// <summary>The receipt (404) at a location the caller may see (403).</summary>
    private async Task<(GoodsReceipt? Value, OperationProblem? Problem)> VisibleAsync(Guid id, CancellationToken cancellationToken)
    {
        var receipt = await db.GoodsReceipts.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (receipt is null)
        {
            return (null, new OperationProblem(StatusCodes.Status404NotFound, ReceiptRules.NotFoundMessage));
        }

        return await access.CanViewAsync(receipt.BranchId, cancellationToken)
            ? (receipt, null)
            : (null, new OperationProblem(StatusCodes.Status403Forbidden, ReceiptRules.NoAccessMessage));
    }

    /// <summary>The receipt (404) at a location the caller operates at (403: may not see it, or may only look).</summary>
    private async Task<(GoodsReceipt? Value, OperationProblem? Problem)> OperableAsync(Guid id, CancellationToken cancellationToken)
    {
        var (receipt, problem) = await VisibleAsync(id, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        return await access.CanOperateAsync(receipt!.BranchId, cancellationToken)
            ? (receipt, null)
            : (null, new OperationProblem(StatusCodes.Status403Forbidden, ReceiptRules.NoOperateMessage));
    }

    /// <summary>
    /// Takes the receipt's row for the transaction while it waits for its control (false when it does not): lines change
    /// only under it, and the control takes it too. The update moves the receipt's version, so a control finished from an
    /// older read is a conflict.
    /// </summary>
    private async Task<bool> HoldAwaitingAsync(Guid id, CancellationToken cancellationToken) =>
        await db.GoodsReceipts.Where(r => r.Id == id && r.Status == ReceiptStatus.AwaitingControl).ExecuteUpdateAsync(
            set => set.SetProperty(r => r.UpdatedAt, clock.GetUtcNow()).SetProperty(r => r.UpdatedBy, user.UserId),
            cancellationToken) == 1;

    private static OperationProblem AlreadyCancelled => new(StatusCodes.Status409Conflict, "Mal kabul zaten iptal edildi.", "receipt");

    private static OperationProblem NotAwaiting => new(StatusCodes.Status409Conflict, ReceiptRules.NotAwaitingMessage, "receipt");

    /// <summary>What a step answers that lost every attempt to a deadlock.</summary>
    private static OperationProblem Busy => new(StatusCodes.Status409Conflict, StockPosting.BusyMessage);

    private static OperationProblem HeaderNotAwaiting => new(StatusCodes.Status409Conflict, ReceiptRules.HeaderNotAwaitingMessage, "receipt");

    private static OperationProblem HeaderStale => new(StatusCodes.Status409Conflict, ReceiptRules.HeaderStaleMessage, "version");
}
