using System.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Notifications;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Picking;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Transfers;

/// <summary>What a transfer endpoint answers: the transfer as it stands, with what a stock step wrote, or why nothing was written.</summary>
internal sealed record TransferOutcome(TransferDetail? Value, OperationProblem? Problem, bool Created = false)
{
    public StockOperationResult? Operation { get; init; }

    /// <summary>The dispatch slip of "Araç çıktı".</summary>
    public DispatchSlipItem? Slip { get; init; }

    /// <summary>What "Teslim al" gave the order the transfer is bound to.</summary>
    public IReadOnlyList<OrderQuantity> ForOrder { get; init; } = [];

    public static implicit operator TransferOutcome(OperationProblem problem) => new(null, problem);

    public IResult ToHttp() => Problem is { } problem ? problem.ToHttp()
        : Operation is { } operation ? Results.Ok(new TransferOperationResult(Value!, operation) { Slip = Slip, ForOrder = ForOrder })
        : Created ? Results.Created($"/api/transfers/{Value!.Header.Id}", Value)
        : Results.Ok(Value);
}

/// <summary>
/// Transferler (T2-06): goods one location sends to another. Opening and cancelling write the document only; its goods move by
/// the posting engine, under the document. The id comes from the form's key, so the same form sent again finds the same
/// transfer.
/// </summary>
internal sealed partial class TransferService(
    InventoryDbContext db,
    StockOperations operations,
    IStockPosting stock,
    PickListService pickLists,
    IProductCatalog catalog,
    IBranchDirectory branches,
    ICompanyDirectory company,
    IUserDirectory users,
    BinAccess access,
    ICurrentUser user,
    IOptionsMonitor<CountLockOptions> countLock,
    NotificationWriter notifications,
    ArrivalNotifications arrivals,
    TimeProvider clock)
{
    public const string NotFoundMessage = "Transfer bulunamadı.";

    public const string NoAccessMessage = "Bu transferin lokasyonlarına erişiminiz yok.";

    public const string NoOperateMessage = "Bu lokasyondan transfer yapma yetkiniz yok.";

    public const string SameBranchMessage = "Mal gönderen lokasyondan başka bir lokasyona gider.";

    public const string ReasonRequiredMessage = "İptal gerekçesini yazın.";

    public const string CancelledMessage = "Bu transfer iptal edilmiş.";

    public const string LeftMessage = "Yola çıkmış transfer iptal edilmez.";

    public const string OrderCancelledMessage = "Bu transferin siparişi iptal edildi; malı rafa geri alın.";


    public const string ReturnFirstMessage = "Bu transferin malı Gidecekler'de; önce rafa geri alın.";

    public const string NotPreparingMessage = "Transfer artık hazırlanmıyor; malı rafa geri alınmaz.";

    public const string AlreadyLeftMessage = "Bu transfer hazırlanmıyor; araç çıkmış ya da transfer iptal edilmiş.";

    public const string OutgoingChangedMessage = "Gidecekler değişti; yenileyip yeniden gönderin.";

    public const string NothingOnTheWayMessage = "Bu transferin yolda malı yok.";

    public const string NoReceiveMessage = "Bu lokasyonda transfer teslim alma yetkiniz yok.";

    public const string NoResolveMessage = "Yolda eksik kalan mala malı gönderen lokasyon karar verir; orada yetkiniz yok.";

    public const string SlipNotFoundMessage = "Sevk fişi bulunamadı.";

    private const string BranchNotFoundMessage = "Lokasyon bulunamadı.";

    /// <summary>A product the form or the transfer asks for, in base units.</summary>
    private sealed record Wanted(Guid ProductId, decimal Quantity)
    {
        /// <summary>What a bound transfer still has allocated (T2-08).</summary>
        public decimal Allocated { get; init; }
    }

    /// <summary>
    /// Opens a transfer (K9): the caller works at the sending location, the receiving one is another location, and the
    /// products are asked for whatever the stock is; nothing is allocated or held. A product named twice adds up.
    /// </summary>
    public async Task<TransferOutcome> OpenAsync(OpenTransferRequest request, CancellationToken cancellationToken)
    {
        if (FormRules.CheckKey(request.IdempotencyKey) is { } wrongKey)
        {
            return wrongKey;
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note?.Length > TransferLimits.NoteLength)
        {
            return OperationProblem.Invalid("note", $"Not en çok {TransferLimits.NoteLength} karakter olabilir.");
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var id = TransferRules.IdFor(companyId, request.IdempotencyKey!);
        var written = await db.Transfers.AsNoTracking().AnyAsync(t => t.Id == id, cancellationToken);
        if (!written && await CheckBranchesAsync(request.SourceBranchId, request.TargetBranchId, cancellationToken) is { } wrongBranch)
        {
            return wrongBranch;
        }

        var (lines, problem) = await ResolveLinesAsync(request.Lines, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (written)
        {
            return await ExistingAsync(id, request, note, lines!, cancellationToken);
        }

        AddOpened(db, id, companyId, await db.NextTransferCodeAsync(cancellationToken), request.SourceBranchId, request.TargetBranchId, note, lines!);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (ApiProblems.IsUniqueViolation(exception, TransferModel.PrimaryKey))
        {
            // The same form, sent twice at once: the other one won.
            db.ChangeTracker.Clear();
            return await ExistingAsync(id, request, note, lines!, cancellationToken);
        }

        db.ChangeTracker.Clear();
        return new TransferOutcome(await ReadDetailAsync(id, cancellationToken), null, Created: true);
    }

    private static void AddOpened(
        InventoryDbContext context, Guid id, Guid companyId, string code, Guid sourceBranchId, Guid targetBranchId, string? note, IReadOnlyList<Wanted> lines)
    {
        context.Transfers.Add(new Transfer
        {
            Id = id,
            CompanyId = companyId,
            Code = code,
            SourceBranchId = sourceBranchId,
            TargetBranchId = targetBranchId,
            Status = TransferStatus.Preparing,
            Note = note,
        });
        context.TransferLines.AddRange(lines.Select((line, i) => new TransferLine
        {
            Id = Guid.CreateVersion7(), TransferId = id, LineNo = i + 1, ProductId = line.ProductId, Quantity = line.Quantity,
        }));
    }

    /// <summary>
    /// İptal (K13b): with a reason, while nothing has left and nothing of it lies in Gidecekler. The header is changed first,
    /// which is the lock a picking waits for (K7), and its open pick list closes after it; then the goods are looked for: one
    /// written before it is seen, one that waits finds the transfer cancelled. The same cancelling sent again is answered as it
    /// stands. One that fetches goods for an order (T2-08, K7) frees what it has allocated here, and the order waits for it again.
    /// </summary>
    public async Task<TransferOutcome> CancelAsync(Guid id, CancelTransferRequest request, CancellationToken cancellationToken)
    {
        var (transfer, problem) = await SentFromHereAsync(id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }


        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason))
        {
            return OperationProblem.Invalid("reason", ReasonRequiredMessage);
        }

        if (reason.Length > TransferLimits.ReasonLength)
        {
            return OperationProblem.Invalid("reason", $"Gerekçe en çok {TransferLimits.ReasonLength} karakter olabilir.");
        }

        var refused = await WriteAsync(async ct =>
        {
            var now = clock.GetUtcNow();
            if (transfer!.OrderId is not null)
            {
                var products = await db.TransferLines.Where(l => l.TransferId == id).Select(l => l.ProductId).ToListAsync(ct);
                await AllocationStore.LockAsync(db, transfer.SourceBranchId, products, ct);
                // Free at the sender again, and waited for again where the order is (T2-13).
                await arrivals.BeforeAsync(
                    [.. products.SelectMany(p => new[] { (transfer.SourceBranchId, p), (transfer.TargetBranchId, p) })], mayRelease: true, transfer.OrderId, ct);
            }

            if (await BoundTransfers.SetCancelledAsync(db, id, user.UserId, reason, now, ct) == 0)
            {
                var stands = await db.Transfers.AsNoTracking().SingleAsync(t => t.Id == id, ct);
                return stands.Status != TransferStatus.Cancelled ? Conflict(LeftMessage)
                    : stands.CancelReason == reason && stands.CancelledBy == user.UserId ? null
                    : Conflict(CancelledMessage);
            }

            if (transfer.OrderId is { } orderId)
            {
                await ReleaseUnsentAsync(
                    db, transfer, (await AllocationStore.LockOrderAsync(db, orderId, ct))!, TransferRules.SenderCancelledWord, now, ct);
                await db.SaveChangesAsync(ct);
            }

            await PickSources.CloseListsAsync(db, new DocumentRef(DocumentKind.Transfer, id), now, ct);
            if (await db.StockQuants.AnyAsync(
                q => q.DocumentKind == DocumentKind.Transfer && q.DocumentId == id && q.BinKind == BinKind.Outgoing && q.Quantity > 0, ct))
            {
                return Conflict(ReturnFirstMessage);
            }

            if (transfer.OrderId is not null)
            {
                await arrivals.AfterAsync(ct);
            }

            return null;
        }, cancellationToken);
        return refused is null ? new TransferOutcome(await ReadDetailAsync(id, cancellationToken), null) : refused;
    }

    private static OperationProblem Conflict(string message) => new(StatusCodes.Status409Conflict, message);

    /// <summary>
    /// One transaction of a step without a movement, its notifications (T2-13) last; refused, it writes nothing; a deadlock starts
    /// it over, with the posting engine's limit, and so do notifications others wrote meanwhile, counted apart like its moved stock.
    /// </summary>
    private async Task<OperationProblem?> WriteAsync(Func<CancellationToken, Task<OperationProblem?>> write, CancellationToken cancellationToken)
    {
        var (deadlocks, overtaken) = (0, 0);
        while (deadlocks < StockPosting.MaxAttempts && overtaken < StockPosting.MaxMovedAttempts)
        {
            db.ChangeTracker.Clear();
            notifications.Clear();
            await using (var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken))
            {
                try
                {
                    var refused = await write(cancellationToken);
                    if (refused is null)
                    {
                        await notifications.SaveAsync(cancellationToken);
                        await transaction.CommitAsync(cancellationToken);
                        notifications.Publish();
                    }

                    return refused;
                }
                catch (Exception exception) when (StockPosting.IsDeadlock(exception))
                {
                    deadlocks++;
                }
                catch (Exception exception) when (ArrivalNotifications.StartsOver(exception))
                {
                    overtaken++;
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(5, 25) * Math.Min(deadlocks + overtaken, StockPosting.MaxAttempts)), cancellationToken);
        }

        return Conflict(StockPosting.BusyMessage);
    }

    internal async Task<OperationProblem?> CheckBranchesAsync(Guid sourceBranchId, Guid targetBranchId, CancellationToken cancellationToken)
    {
        if (sourceBranchId == Guid.Empty)
        {
            return OperationProblem.Invalid("sourceBranchId", "Gönderen lokasyonu seçin.");
        }

        if (targetBranchId == Guid.Empty)
        {
            return OperationProblem.Invalid("targetBranchId", "Teslim alan lokasyonu seçin.");
        }

        if (await branches.FindAsync(sourceBranchId, cancellationToken) is null)
        {
            return OperationProblem.Invalid("sourceBranchId", BranchNotFoundMessage);
        }

        if (!await access.CanOperateAsync(sourceBranchId, cancellationToken))
        {
            return new OperationProblem(StatusCodes.Status403Forbidden, NoOperateMessage);
        }

        return targetBranchId == sourceBranchId ? OperationProblem.Invalid("targetBranchId", SameBranchMessage)
            : await branches.FindAsync(targetBranchId, cancellationToken) is null ? OperationProblem.Invalid("targetBranchId", BranchNotFoundMessage)
            : null;
    }

    /// <summary>The form's products in base units, one line per product: the card exists, is not serial-tracked and has the unit.</summary>
    private async Task<(List<Wanted>? Lines, OperationProblem? Problem)> ResolveLinesAsync(
        IReadOnlyList<TransferProduct>? lines, CancellationToken cancellationToken)
    {
        if (lines is not { Count: > 0 })
        {
            return (null, OperationProblem.Invalid("lines", "En az bir satır girin."));
        }

        if (lines.Count > TransferLimits.MaxLines)
        {
            return (null, OperationProblem.Invalid("lines", $"Bir transferde en çok {TransferLimits.MaxLines} satır olur."));
        }

        if (lines.Any(l => l is null))
        {
            return (null, OperationProblem.Invalid("lines", "Boş satır gönderilemez."));
        }

        var products = await catalog.FindManyAsync([.. lines.Select(l => l.ProductId).Distinct()], cancellationToken);
        var factors = lines.Any(l => l.UnitId is not null)
            ? await catalog.GetUnitFactorsAsync([.. lines.Where(l => l.UnitId is not null).Select(l => l.ProductId).Distinct()], cancellationToken)
            : new Dictionary<Guid, IReadOnlyDictionary<Guid, decimal>>();
        var wanted = new List<Wanted>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            (List<Wanted>?, OperationProblem?) Wrong(string field, string message) => (null, OperationProblem.Invalid($"lines[{i}].{field}", message));

            if (!products.TryGetValue(line.ProductId, out var product))
            {
                return Wrong("productId", line.ProductId == Guid.Empty ? "Ürünü seçin." : "Stok kartı bulunamadı.");
            }

            if (product.TrackingType == TrackingType.Serial)
            {
                return Wrong("productId", StockPosting.SerialMessage);
            }

            if (StockQuantityRules.Check(line.Quantity) is { } wrongQuantity)
            {
                return Wrong("quantity", wrongQuantity);
            }

            var factor = 1m;
            if (line.UnitId is { } unitId && unitId != product.BaseUnitId
                && factors.GetValueOrDefault(product.Id)?.TryGetValue(unitId, out factor) != true)
            {
                return Wrong("unitId", "Bu ürün bu birimi kullanmıyor.");
            }

            var (quantity, wrongBase) = StockQuantityRules.ToBase(line.Quantity, factor, product.BaseUnitAllowsFraction);
            if (wrongBase is not null)
            {
                return Wrong("quantity", wrongBase);
            }

            wanted.Add(new Wanted(product.Id, quantity));
        }

        return ([.. wanted.GroupBy(w => w.ProductId).Select(g => new Wanted(g.Key, g.Sum(w => w.Quantity)))], null);
    }

    /// <summary>The transfer a key already opened, answered as it stands (403 for who may not see it); 409 when the form is another one.</summary>
    private async Task<TransferOutcome> ExistingAsync(
        Guid id, OpenTransferRequest request, string? note, IReadOnlyList<Wanted> lines, CancellationToken cancellationToken)
    {
        var (transfer, problem) = await VisibleAsync(id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var written = await db.TransferLines.AsNoTracking().Where(l => l.TransferId == id).OrderBy(l => l.LineNo)
            .Select(l => new Wanted(l.ProductId, l.Quantity)).ToListAsync(cancellationToken);
        return (transfer!.SourceBranchId, transfer.TargetBranchId, transfer.Note) == (request.SourceBranchId, request.TargetBranchId, note) && written.SequenceEqual(lines)
            ? new TransferOutcome(await ReadDetailAsync(id, cancellationToken), null)
            : new OperationProblem(StatusCodes.Status409Conflict, StockPosting.KeyReusedMessage, "idempotencyKey");
    }

    /// <summary>The transfer as it stands: 404 when it does not exist, 403 when the caller sees neither of its locations (K15).</summary>
    private async Task<(Transfer? Transfer, OperationProblem? Problem)> VisibleAsync(Guid id, CancellationToken cancellationToken)
    {
        var transfer = await db.Transfers.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (transfer is null)
        {
            return (null, new OperationProblem(StatusCodes.Status404NotFound, NotFoundMessage));
        }

        return await access.CanViewAsync(transfer.SourceBranchId, cancellationToken) || await access.CanViewAsync(transfer.TargetBranchId, cancellationToken)
            ? (transfer, null)
            : (null, new OperationProblem(StatusCodes.Status403Forbidden, NoAccessMessage));
    }

    /// <summary>The transfer for a step of its sender: the caller works at the sending location.</summary>
    private async Task<(Transfer? Transfer, OperationProblem? Problem)> SentFromHereAsync(Guid id, CancellationToken cancellationToken)
    {
        var (transfer, problem) = await VisibleAsync(id, cancellationToken);
        return problem is null && !await access.CanOperateAsync(transfer!.SourceBranchId, cancellationToken)
            ? (null, new OperationProblem(StatusCodes.Status403Forbidden, NoOperateMessage))
            : (transfer, problem);
    }
}
