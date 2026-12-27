using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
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
/// Toplama listesi (T2-04): opened for what an order has allocated, with one stored suggestion per line; it writes, holds and
/// locks no stock. Its id comes from the form's key, so the same form sent again finds the same list. Picking
/// (<see cref="PickAsync"/>) moves goods into Gidecekler under the order, wherever the worker found them; the state is repaired
/// against the ledger and the order whenever the list is read (ADR 0009).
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

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>
    /// Opens a list (K1, K4): (1) its id from the key, and a list already there is answered as it stands; (2) the order exists,
    /// is an open Sipariş and the caller may operate at its location; (3) it has no other open list (409 with that list);
    /// (4) what it has allocated is planned over the shelves in the smart pick's order, bins in a count left out; what they do
    /// not cover becomes a line without a shelf; (5) the header and lines are written together. Of two forms at once the
    /// unique indexes let one through.
    /// </summary>
    public async Task<PickOutcome<PickListDetail>> OpenAsync(OpenPickListRequest request, CancellationToken cancellationToken)
    {
        if (CheckKey(request.IdempotencyKey) is { } wrongKey)
        {
            return wrongKey;
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note?.Length > PickRules.NoteLength)
        {
            return OperationProblem.Invalid("note", $"Not en çok {PickRules.NoteLength} karakter olabilir.");
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var id = PickRules.IdFor(companyId, request.IdempotencyKey!);
        if (await ExistingAsync(id, request.OrderId, cancellationToken) is { } existing)
        {
            return existing;
        }

        var order = await db.CustomerOrders.AsNoTracking().SingleOrDefaultAsync(o => o.Id == request.OrderId, cancellationToken);
        if (order is null)
        {
            return new OperationProblem(StatusCodes.Status404NotFound, CustomerOrderService.NotFoundMessage);
        }

        if (!await access.CanOperateAsync(order.BranchId, cancellationToken))
        {
            return new OperationProblem(StatusCodes.Status403Forbidden, NoOperateMessage);
        }

        if (order.Type != CustomerOrderType.Order)
        {
            return OperationProblem.Invalid("orderId", OrdersOnlyMessage);
        }

        var source = (await PickSources.ReadAsync(db, [order.Document], cancellationToken))[order.Document];
        if (!source.IsOpen)
        {
            return OperationProblem.Invalid("orderId", SourceClosedMessage);
        }

        if (await OpenOfAsync(order.Id, cancellationToken) is { } open)
        {
            // A concurrent send of the same key may have opened it since the look by key above.
            return open.Id == id ? (await ExistingAsync(id, order.Id, cancellationToken))! : AlreadyOpen(open);
        }

        if (source.Allocated.Count == 0)
        {
            return OperationProblem.Invalid("orderId", PickRules.NothingAllocatedMessage);
        }

        var planned = await PlanAsync(source, cancellationToken);
        db.PickLists.Add(new PickList
        {
            Id = id,
            CompanyId = companyId,
            Code = await db.NextPickListCodeAsync(cancellationToken),
            BranchId = source.BranchId,
            SourceDocumentKind = source.Document.Kind,
            SourceDocumentId = source.Document.Id,
            Note = note,
        });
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
            // A concurrent send of the same key won (answer with its list), or another form opened the order's list first.
            db.ChangeTracker.Clear();
            return await ExistingAsync(id, order.Id, cancellationToken)
                ?? (await OpenOfAsync(order.Id, cancellationToken) is { } winner
                    ? AlreadyOpen(winner)
                    : new OperationProblem(StatusCodes.Status409Conflict, StockPosting.BusyMessage));
        }

        db.ChangeTracker.Clear();
        return new PickOutcome<PickListDetail>(await ReadDetailAsync(id, cancellationToken), null, Created: true);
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

    /// <summary>The open list of an order as it stands after a repair; null when it has none.</summary>
    public async Task<OpenPickList?> OpenOfAsync(Guid orderId, CancellationToken cancellationToken)
    {
        await RepairAsync(db.PickLists.Where(l => l.SourceDocumentId == orderId), cancellationToken);
        return await db.PickLists.AsNoTracking()
            .Where(l => l.SourceDocumentId == orderId && l.ClosedAt == null
                && (l.SourceDocumentKind == DocumentKind.Reservation || l.SourceDocumentKind == DocumentKind.CustomerOrder))
            .Select(l => new OpenPickList(l.Id, l.Code))
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>The open list of an order for its screen; null for a user who may not see pick lists.</summary>
    public async Task<OpenPickList?> OpenForScreenAsync(Guid orderId, CancellationToken cancellationToken) =>
        await operations.MayAsync(PickListPermissions.View) ? await OpenOfAsync(orderId, cancellationToken) : null;

    private static PickOutcome<PickListDetail> AlreadyOpen(OpenPickList list) =>
        new(null, new OperationProblem(StatusCodes.Status409Conflict, $"Bu siparişin açık toplama listesi var: {list.Code}")) { List = list };

    /// <summary>
    /// The lines of a new list: each product's allocated quantity over the shelves and Gelenler of the location in the pick
    /// order. What no usable shelf covers takes the condition it lies in (a shelf in a count) or the default one.
    /// </summary>
    private async Task<IReadOnlyList<PlannedPick>> PlanAsync(PickSource source, CancellationToken cancellationToken)
    {
        var standard = await db.StorageConditions.AsNoTracking().OrderByDescending(c => c.IsDefault).ThenBy(c => c.Priority).Select(c => c.Id).FirstAsync(cancellationToken);
        var wants = new List<PickWant>(source.Allocated.Count);
        foreach (var (productId, quantity) in source.Allocated)
        {
            var filter = new CandidateFilter(productId, [source.BranchId], [BinKind.Shelf, BinKind.Incoming], DocumentRef.None);
            var usable = PickOrder.Allocate(PickOrder.Sort(await picker.CandidatesAsync(filter with { SkipCountLocked = true }, cancellationToken), source.BranchId), quantity);
            var uncovered = standard;
            if (usable.Sum(p => p.Take) < quantity)
            {
                var taken = usable.Select(p => p.Candidate.QuantId).ToHashSet();
                uncovered = PickOrder.Sort(await picker.CandidatesAsync(filter, cancellationToken), source.BranchId)
                    .Where(c => !taken.Contains(c.QuantId)).Select(c => (Guid?)c.ConditionId).FirstOrDefault() ?? standard;
            }

            wants.Add(new PickWant(
                productId, quantity,
                [.. usable.Select(p => new PickSpot(p.Candidate.BinId, p.Candidate.BinSortKey, p.Candidate.BatchId, p.Candidate.ConditionId, p.Take))],
                uncovered));
        }

        return PickRules.Plan(wants);
    }

    private static OperationProblem? CheckKey(string? key) =>
        string.IsNullOrWhiteSpace(key) ? OperationProblem.Invalid("idempotencyKey", PickRules.KeyRequiredMessage)
        : key.Length > MovementRules.KeyLength ? OperationProblem.Invalid("idempotencyKey", $"İşlem anahtarı en çok {MovementRules.KeyLength} karakter olabilir.")
        : null;

    /// <summary>
    /// The list a key already opened, answered as it stands (403 at a location the caller may not see); 409 when the form
    /// names another order, so the key was not that form's; null when none.
    /// </summary>
    private async Task<PickOutcome<PickListDetail>?> ExistingAsync(Guid id, Guid orderId, CancellationToken cancellationToken)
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

        if (list.SourceDocumentId != orderId)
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
