using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Inventory.Transfers;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Picking;

/// <summary>What a pick list endpoint answers: a value, or why nothing was written.</summary>
internal sealed record PickOutcome<T>(T? Value, OperationProblem? Problem, bool Created = false)
    where T : class
{
    /// <summary>The open list of the source, when that is why no second one was opened.</summary>
    public OpenPickList? List { get; init; }

    public static implicit operator PickOutcome<T>(OperationProblem problem) => new(null, problem);

    public IResult ToHttp(Func<T, Guid> id) => Problem is { } problem
        ? List is { } list
            ? Results.Problem(statusCode: problem.Status, title: problem.Message, detail: problem.Message, extensions: new Dictionary<string, object?> { ["list"] = list })
            : problem.ToHttp()
        : Created
            ? Results.Created($"/api/picking/{id(Value!)}", Value)
            : Results.Ok(Value);
}

/// <summary>
/// Toplama listesi (T2-04): opened for what an order has allocated or a transfer still asks for (T2-06), with one stored
/// suggestion per line; it writes, holds and locks no stock. Its id comes from the form's key, so the same form sent again
/// finds the same list. Picking (<see cref="PickAsync"/>) moves goods into Gidecekler under that document, wherever the
/// worker found them; the state is repaired against the ledger and the document whenever the list is read (ADR 0009).
/// </summary>
internal sealed partial class PickListService(
    InventoryDbContext db,
    IStockPosting stock,
    StockPicker picker,
    StockOperations operations,
    IProductCatalog catalog,
    IPartyDirectory parties,
    IBranchDirectory branches,
    ICompanyDirectory company,
    IUserDirectory users,
    BinAccess access,
    ICurrentUser user,
    TimeProvider clock)
{
    public const string NoAccessMessage = "Bu lokasyonun toplama listelerine erişiminiz yok.";

    public const string NoOperateMessage = "Bu lokasyonda toplama yetkiniz yok.";

    public const string NotFoundMessage = "Toplama listesi bulunamadı.";

    public const string SourceClosedMessage = "Bu sipariş kapalı; toplama listesi açılmaz.";

    public const string OrdersOnlyMessage = "Toplama listesi yalnız sipariş için açılır; ayırmanın malı zaten ayrılmıştır.";

    public const string OneSourceMessage = "Toplama listesi bir sipariş ya da bir transfer için açılır.";

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>
    /// Opens a list (K1, K4; T2-06, K10): (1) its id from the key, and a list already there is answered as it stands; (2) the
    /// order exists and is an open Sipariş, or the transfer exists and is being prepared, and the caller may operate at its
    /// (sending) location; (3) it has no other open list (409 with that list); (4) what the order has allocated or the
    /// transfer still wants is planned over the shelves in the smart pick's order, bins in a count left out; what they do
    /// not cover becomes a line without a shelf; (5) the header and lines are written together. Of two forms at once the
    /// unique indexes let one through.
    /// </summary>
    public async Task<PickOutcome<PickListDetail>> OpenAsync(OpenPickListRequest request, CancellationToken cancellationToken)
    {
        if (CheckKey(request.IdempotencyKey) is { } wrongKey)
        {
            return wrongKey;
        }

        if (request.OrderId is null == request.TransferId is null)
        {
            return OperationProblem.Invalid("orderId", OneSourceMessage);
        }

        var sourceId = request.OrderId ?? request.TransferId!.Value;
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note?.Length > PickRules.NoteLength)
        {
            return OperationProblem.Invalid("note", $"Not en çok {PickRules.NoteLength} karakter olabilir.");
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var id = PickRules.IdFor(companyId, request.IdempotencyKey!);
        if (await ExistingAsync(id, sourceId, cancellationToken) is { } existing)
        {
            return existing;
        }

        var (document, problem) = request.OrderId is not null ? await OrderAsync(sourceId, cancellationToken) : await TransferAsync(sourceId, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var list = new PickList { Id = id, CompanyId = companyId, Code = string.Empty, BranchId = default, Note = note };
        return document.Kind != DocumentKind.Transfer
            ? await OpenAsync(document, list, cancellationToken)
            : await UnderTransferAsync(document.Id, _ => OpenAsync(document, list, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Opens the list of a transfer "Depodan getir" just asked for at the counter (T2-08, K10): a consequence of that request, so
    /// nobody's right at the sender is asked for, and none comes of it. The caller stands as who opened it. A transfer that has or
    /// had a list, or is not prepared any more, gets none. Null when nothing is wrong.
    /// </summary>
    public async Task<OperationProblem?> OpenForFetchAsync(Guid transferId, string key, CancellationToken cancellationToken)
    {
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var document = new DocumentRef(DocumentKind.Transfer, transferId);
        var list = new PickList { Id = PickRules.FetchIdFor(companyId, key), CompanyId = companyId, Code = string.Empty, BranchId = default };
        var outcome = await UnderTransferAsync(
            transferId,
            async preparing => !preparing || await PickSources.Of(db.PickLists, document).AnyAsync(cancellationToken)
                ? new PickOutcome<PickListDetail>(null, null)
                : await OpenAsync(document, list, cancellationToken),
            cancellationToken);
        return outcome.Problem;
    }

    /// <summary>
    /// Opens a transfer's list under the transfer's lock, which says whether it is still prepared: what it wants changes with
    /// every return. A number once drawn stays with the form when a deadlock starts it over.
    /// </summary>
    private async Task<PickOutcome<PickListDetail>> UnderTransferAsync(
        Guid transferId, Func<bool, Task<PickOutcome<PickListDetail>>> open, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= StockPosting.MaxAttempts; attempt++)
        {
            await using (var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken))
            {
                try
                {
                    var outcome = await open(await TransferRules.LockPreparingAsync(db, transferId, cancellationToken));
                    if (outcome.Created)
                    {
                        await transaction.CommitAsync(cancellationToken);
                    }

                    return outcome;
                }
                catch (Exception exception) when (StockPosting.IsDeadlock(exception))
                {
                    db.ChangeTracker.Clear();
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(5, 25) * attempt), cancellationToken);
        }

        return new OperationProblem(StatusCodes.Status409Conflict, StockPosting.BusyMessage);
    }

    /// <summary>Steps 2 to 5 of <see cref="OpenAsync(OpenPickListRequest, CancellationToken)"/> for a document that is there.</summary>
    private async Task<PickOutcome<PickListDetail>> OpenAsync(DocumentRef document, PickList list, CancellationToken cancellationToken)
    {
        var (id, sourceId) = (list.Id, document.Id);
        var forTransfer = document.Kind == DocumentKind.Transfer;
        var field = forTransfer ? "transferId" : "orderId";
        var source = (await PickSources.ReadAsync(db, [document], cancellationToken))[document];
        if (!source.IsOpen)
        {
            return OperationProblem.Invalid(field, forTransfer ? PickSources.TransferClosedMessage : SourceClosedMessage);
        }

        if (await OpenOfAsync(document, cancellationToken) is { } open)
        {
            // A concurrent send of the same key may have opened it since the look by key above.
            return open.Id == id ? (await ExistingAsync(id, sourceId, cancellationToken))! : AlreadyOpen(open, forTransfer);
        }

        if (source.Allocated.Count == 0)
        {
            return OperationProblem.Invalid(field, source.NothingMessage);
        }

        var planned = await PlanAsync(source, cancellationToken);
        list.Code = list.Code.Length > 0 ? list.Code : await db.NextPickListCodeAsync(cancellationToken);
        (list.BranchId, list.SourceDocumentKind, list.SourceDocumentId) = (source.BranchId, source.Document.Kind, source.Document.Id);
        db.PickLists.Add(list);
        db.PickListLines.AddRange(planned.Select((line, i) => new PickListLine
        {
            Id = Guid.CreateVersion7(),
            ListId = id,
            LineNo = i + 1,
            ProductId = line.ProductId,
            ConditionId = line.ConditionId,
            BatchId = line.BatchId,
            SuggestedBinId = line.BinId,
            PlannedQuantity = line.Quantity,
        }));

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (
            ApiProblems.IsUniqueViolation(exception, PickingModel.PrimaryKey) || ApiProblems.IsUniqueViolation(exception, PickingModel.OpenSourceIndex))
        {
            // A concurrent send of the same key won (answer with its list), or another form opened the document's list first.
            db.ChangeTracker.Clear();
            return await ExistingAsync(id, sourceId, cancellationToken)
                ?? (await OpenOfAsync(document, cancellationToken) is { } winner
                    ? AlreadyOpen(winner, forTransfer)
                    : new OperationProblem(StatusCodes.Status409Conflict, StockPosting.BusyMessage));
        }

        db.ChangeTracker.Clear();
        return new PickOutcome<PickListDetail>(await ReadDetailAsync(id, cancellationToken), null, Created: true);
    }

    /// <summary>The order a list is asked for, once the caller may open one there.</summary>
    private async Task<(DocumentRef Document, OperationProblem? Problem)> OrderAsync(Guid id, CancellationToken cancellationToken)
    {
        var order = await db.CustomerOrders.AsNoTracking().SingleOrDefaultAsync(o => o.Id == id, cancellationToken);
        return order is null ? (default, new OperationProblem(StatusCodes.Status404NotFound, CustomerOrderService.NotFoundMessage))
            : !await access.CanOperateAsync(order.BranchId, cancellationToken) ? (default, new OperationProblem(StatusCodes.Status403Forbidden, NoOperateMessage))
            : order.Type != CustomerOrderType.Order ? (default, OperationProblem.Invalid("orderId", OrdersOnlyMessage))
            : (order.Document, null);
    }

    /// <summary>The transfer a list is asked for, once the caller works at the location that sends it.</summary>
    private async Task<(DocumentRef Document, OperationProblem? Problem)> TransferAsync(Guid id, CancellationToken cancellationToken)
    {
        var transfer = await db.Transfers.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, cancellationToken);
        return transfer is null ? (default, new OperationProblem(StatusCodes.Status404NotFound, TransferService.NotFoundMessage))
            : !await access.CanOperateAsync(transfer.SourceBranchId, cancellationToken) ? (default, new OperationProblem(StatusCodes.Status403Forbidden, NoOperateMessage))
            : (new DocumentRef(DocumentKind.Transfer, id), null);
    }

    /// <summary>
    /// Listeyi kapat (K10): with a reason; what was picked stays in Gidecekler. One closed by hand already is answered as it
    /// stands (the same click twice, K9); one the system closed answers 409.
    /// </summary>
    public async Task<PickOutcome<PickListDetail>> CloseAsync(Guid id, ClosePickListRequest request, CancellationToken cancellationToken)
    {
        var (list, problem) = await VisibleAsync(id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (!await access.CanOperateAsync(list!.BranchId, cancellationToken))
        {
            return new OperationProblem(StatusCodes.Status403Forbidden, NoOperateMessage);
        }

        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason))
        {
            return OperationProblem.Invalid("reason", PickRules.ReasonRequiredMessage);
        }

        if (reason.Length > PickRules.ReasonLength)
        {
            return OperationProblem.Invalid("reason", $"Gerekçe en çok {PickRules.ReasonLength} karakter olabilir.");
        }

        await RepairListAsync(id, cancellationToken);
        var now = clock.GetUtcNow();
        var closed = await db.PickLists
            .Where(l => l.Id == id && l.ClosedAt == null)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(l => l.ClosedAt, now)
                    .SetProperty(l => l.ClosedBy, user.UserId)
                    .SetProperty(l => l.CloseKind, PickCloseKind.Manual)
                    .SetProperty(l => l.CloseReason, reason)
                    .SetProperty(l => l.UpdatedAt, now)
                    .SetProperty(l => l.UpdatedBy, user.UserId),
                cancellationToken);
        var after = await ReadDetailAsync(id, cancellationToken);
        return closed == 0 && after.Header.CloseKind != PickCloseKind.Manual
            ? new OperationProblem(StatusCodes.Status409Conflict, PickRules.ClosedMessage, "list")
            : new PickOutcome<PickListDetail>(after, null);
    }

    /// <summary>The open list of an order or a transfer as it stands after a repair; null when it has none.</summary>
    public async Task<OpenPickList?> OpenOfAsync(DocumentRef source, CancellationToken cancellationToken)
    {
        await RepairAsync(PickSources.Of(db.PickLists, source), cancellationToken);
        return await PickSources.Of(db.PickLists.AsNoTracking(), source)
            .Where(l => l.ClosedAt == null)
            .Select(l => new OpenPickList(l.Id, l.Code))
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>The open list of an order or a transfer for its screen; null for a user who may not see pick lists.</summary>
    public async Task<OpenPickList?> OpenForScreenAsync(DocumentRef source, CancellationToken cancellationToken) =>
        await operations.MayAsync(PickListPermissions.View) ? await OpenOfAsync(source, cancellationToken) : null;

    private static PickOutcome<PickListDetail> AlreadyOpen(OpenPickList list, bool forTransfer) =>
        new(null, new OperationProblem(
            StatusCodes.Status409Conflict, $"Bu {(forTransfer ? "transferin" : "siparişin")} açık toplama listesi var: {list.Code}")) { List = list };

    /// <summary>
    /// The lines of a new list: each product's quantity (allocated, or still wanted by a transfer) over the shelves and Gelenler of the location in the pick
    /// order. What no usable shelf covers takes the condition it lies in (a shelf in a count) or the default one.
    /// </summary>
    private async Task<IReadOnlyList<PlannedPick>> PlanAsync(PickSource source, CancellationToken cancellationToken)
    {
        var standard = await db.StorageConditions.AsNoTracking().OrderByDescending(c => c.IsDefault).ThenBy(c => c.Priority).Select(c => c.Id).FirstAsync(cancellationToken);
        var shelves = await picker.OnShelvesAsync(source.BranchId, [.. source.Allocated.Select(a => a.Key)], cancellationToken);
        var wants = new List<PickWant>(source.Allocated.Count);
        foreach (var (productId, quantity) in source.Allocated)
        {
            var usable = PickOrder.Allocate(PickOrder.Sort(shelves[productId].Where(g => !g.InCount).Select(g => g.Candidate), source.BranchId), quantity);
            var uncovered = standard;
            if (usable.Sum(p => p.Take) < quantity)
            {
                var taken = usable.Select(p => p.Candidate.QuantId).ToHashSet();
                uncovered = PickOrder.Sort(shelves[productId].Select(g => g.Candidate), source.BranchId)
                    .Where(c => !taken.Contains(c.QuantId)).Select(c => (Guid?)c.ConditionId).FirstOrDefault() ?? standard;
            }

            wants.Add(new PickWant(
                productId, quantity,
                [.. usable.Select(p => new PickSpot(p.Candidate.BinId, p.Candidate.BinSortKey, p.Candidate.BatchId, p.Candidate.ConditionId, p.Take))],
                uncovered));
        }

        return PickRules.Plan(wants);
    }

    internal static OperationProblem? CheckKey(string? key) =>
        string.IsNullOrWhiteSpace(key) ? OperationProblem.Invalid("idempotencyKey", PickRules.KeyRequiredMessage)
        : key.Length > MovementRules.KeyLength ? OperationProblem.Invalid("idempotencyKey", $"İşlem anahtarı en çok {MovementRules.KeyLength} karakter olabilir.")
        : null;

    /// <summary>
    /// The list a key already opened, answered as it stands (403 at a location the caller may not see); 409 when the form
    /// names another document, so the key was not that form's; null when none.
    /// </summary>
    private async Task<PickOutcome<PickListDetail>?> ExistingAsync(Guid id, Guid sourceId, CancellationToken cancellationToken)
    {
        var list = await db.PickLists.AsNoTracking().SingleOrDefaultAsync(l => l.Id == id, cancellationToken);
        if (list is null)
        {
            return null;
        }

        if (!await access.CanViewAsync(list.BranchId, cancellationToken))
        {
            return new OperationProblem(StatusCodes.Status403Forbidden, NoAccessMessage);
        }

        if (list.SourceDocumentId != sourceId)
        {
            return new OperationProblem(StatusCodes.Status409Conflict, StockPosting.KeyReusedMessage, "idempotencyKey");
        }

        await RepairListAsync(id, cancellationToken);
        return new PickOutcome<PickListDetail>(await ReadDetailAsync(id, cancellationToken), null);
    }

    /// <summary>The list as it stands: 404 when it does not exist, 403 at a location the caller may not see.</summary>
    private async Task<(PickList? List, OperationProblem? Problem)> VisibleAsync(Guid id, CancellationToken cancellationToken)
    {
        var list = await db.PickLists.AsNoTracking().SingleOrDefaultAsync(l => l.Id == id, cancellationToken);
        if (list is null)
        {
            return (null, new OperationProblem(StatusCodes.Status404NotFound, NotFoundMessage));
        }

        return await access.CanViewAsync(list.BranchId, cancellationToken)
            ? (list, null)
            : (null, new OperationProblem(StatusCodes.Status403Forbidden, NoAccessMessage));
    }

    private static string Amount(decimal quantity) => quantity.ToString("0.###", Turkish);
}
