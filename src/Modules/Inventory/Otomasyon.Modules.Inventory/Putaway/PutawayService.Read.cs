using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Putaway;

internal sealed partial class PutawayService
{
    public const int DefaultTake = 50;

    public const int MaxTake = 200;

    private static readonly string[] States = ["open", "closed", "all"];

    /// <summary>
    /// What a location's Gelenler holds for a new list (<c>GET /api/putaway/incoming</c>): per product and condition,
    /// with what the open lists plan, what is available and the shelf a list would suggest. 403 at a location the caller
    /// may not see.
    /// </summary>
    public async Task<(IncomingGoods? Value, OperationProblem? Problem)> IncomingAsync(
        Guid branchId, DocumentKind? sourceKind, Guid? sourceId, CancellationToken cancellationToken)
    {
        var branch = await branches.FindAsync(branchId, cancellationToken);
        if (branch is null)
        {
            return (null, new OperationProblem(StatusCodes.Status404NotFound, "Lokasyon bulunamadı."));
        }

        if (!await access.CanViewAsync(branchId, cancellationToken))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, NoAccessMessage));
        }

        var source = sourceKind is { } kind && sourceId is { } id ? new DocumentRef(kind, id) : DocumentRef.None;
        if ((sourceKind is null) != (sourceId is null) || (!source.IsNone && (source.Kind == DocumentKind.None || source.Id == Guid.Empty)))
        {
            return (null, OperationProblem.Invalid("sourceId", SourceMessage));
        }

        return (new IncomingGoods(branch.Id, branch.Code, source, await IncomingItemsAsync(branchId, source, cancellationToken)), null);
    }

    /// <summary>
    /// A page of the lists at the locations the caller may see: open ones by default, the newest first. The open lists of
    /// the filter (and the completed ones a reversal touched) are repaired first, so Açık and its count are right.
    /// </summary>
    public async Task<(PutawayListPage? Value, OperationProblem? Problem)> ListAsync(
        Guid? branchId, string? state, Guid? productId, string? q, int? skip, int? take, CancellationToken cancellationToken)
    {
        var (query, problem) = await FilteredAsync(branchId, state, productId, q, skip, take, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        var total = await query!.CountAsync(cancellationToken);
        var page = await query!
            .OrderByDescending(l => l.CreatedAt)
            .ThenByDescending(l => l.Code)
            .Skip(skip ?? 0)
            .Take(take ?? DefaultTake)
            .ToListAsync(cancellationToken);
        var views = await BuildAsync(page, detailed: false, cancellationToken);
        return (new PutawayListPage(total, [.. views.Select(v => v.Header)]), null);
    }

    /// <summary>Ayrıntılı Liste: the lines of the filtered lists, a page of them, with each line's list.</summary>
    public async Task<(PutawayLinePage? Value, OperationProblem? Problem)> LinesAsync(
        Guid? branchId, string? state, Guid? productId, string? q, int? skip, int? take, CancellationToken cancellationToken)
    {
        var (query, problem) = await FilteredAsync(branchId, state, productId, q, skip, take, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        var lines =
            from line in db.PutawayListLines.AsNoTracking()
            join list in query! on line.ListId equals list.Id
            where productId == null || line.ProductId == productId
            select new { line.ListId, list.CreatedAt, list.Code, line.LineNo };
        var total = await lines.CountAsync(cancellationToken);
        var keys = await lines
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Code).ThenBy(x => x.LineNo)
            .Skip(skip ?? 0).Take(take ?? DefaultTake)
            .ToListAsync(cancellationToken);
        var listIds = keys.Select(k => k.ListId).Distinct().ToList();
        var lists = await db.PutawayLists.AsNoTracking().Where(l => listIds.Contains(l.Id)).ToListAsync(cancellationToken);
        var views = (await BuildAsync(lists, detailed: false, cancellationToken)).ToDictionary(v => v.Header.Id);
        var rows = keys.Select(k =>
        {
            var view = views[k.ListId];
            var line = view.Lines.Single(l => l.LineNo == k.LineNo);
            return new PutawayLineRow(
                view.Header.Id, view.Header.Code, view.Header.BranchId, view.Header.BranchCode, view.Header.IsOpen, view.Header.CreatedAt,
                line.ProductId, line.InternalCode, line.Designation, line.ConditionName, line.Planned, line.Shelved, line.Remaining, line.SuggestedBinCode);
        });
        return (new PutawayLinePage(total, [.. rows]), null);
    }

    /// <summary>A list with its lines, shelvings and suggestions; 403 at a location the caller may not see.</summary>
    public async Task<(PutawayDetail? Value, OperationProblem? Problem)> DetailAsync(Guid id, CancellationToken cancellationToken)
    {
        var (_, problem) = await VisibleAsync(id, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        await RepairAsync(db.PutawayLists.Where(l => l.Id == id), cancellationToken, includeClosed: true);
        return (await ReadDetailAsync(id, cancellationToken), null);
    }

    /// <summary>
    /// "Raflanacak" (K9): how many products lie in Gelenler, per location, at the locations the caller may see. It counts
    /// stock, not lists: goods on no list count as well.
    /// </summary>
    public async Task<(PutawaySummary? Value, OperationProblem? Problem)> SummaryAsync(Guid? branchId, CancellationToken cancellationToken)
    {
        var visible = (await access.ListAsync(cancellationToken)).Select(e => e.BranchId).ToList();
        if (branchId is { } only && !visible.Contains(only))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, NoAccessMessage));
        }

        var waiting = await db.StockQuants.AsNoTracking()
            .Where(q => q.BinKind == BinKind.Incoming && q.Quantity > 0 && q.DocumentKind == DocumentKind.None && visible.Contains(q.BranchId)
                && (branchId == null || q.BranchId == branchId))
            .Select(q => new { q.BranchId, q.ProductId })
            .Distinct()
            .CountAsync(cancellationToken);
        return (new PutawaySummary(waiting), null);
    }

    /// <summary>The detail of a list whose state was repaired.</summary>
    private async Task<PutawayDetail> ReadDetailAsync(Guid id, CancellationToken cancellationToken)
    {
        var list = await db.PutawayLists.AsNoTracking().SingleAsync(l => l.Id == id, cancellationToken);
        return (await BuildAsync([list], detailed: true, cancellationToken))[0];
    }

    /// <summary>Puts the states of the filtered lists right, for an export that reads them in a snapshot afterwards.</summary>
    internal async Task<OperationProblem?> RepairFilteredAsync(Guid? branchId, string? state, Guid? productId, string? q, CancellationToken cancellationToken) =>
        (await FilteredAsync(branchId, state, productId, q, skip: null, take: null, cancellationToken)).Problem;

    /// <summary>The checked filter of the list and its lines, the open lists in it repaired.</summary>
    private async Task<(IQueryable<PutawayList>? Query, OperationProblem? Problem)> FilteredAsync(
        Guid? branchId, string? state, Guid? productId, string? q, int? skip, int? take, CancellationToken cancellationToken)
    {
        var wanted = string.IsNullOrWhiteSpace(state) ? "open" : state.Trim().ToLowerInvariant();
        if (!States.Contains(wanted))
        {
            return (null, OperationProblem.Invalid("state", "Durum open, closed ya da all olmalı."));
        }

        if (skip < 0)
        {
            return (null, OperationProblem.Invalid("skip", "Atlanacak satır sayısı eksi olamaz."));
        }

        if (take is < 1 or > MaxTake)
        {
            return (null, OperationProblem.Invalid("take", $"Bir sayfada 1 ile {MaxTake} arası satır istenebilir."));
        }

        var visible = (await access.ListAsync(cancellationToken)).Select(e => e.BranchId).ToList();
        if (branchId is { } only && !visible.Contains(only))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, NoAccessMessage));
        }

        var query = db.PutawayLists.AsNoTracking().Where(l => visible.Contains(l.BranchId));
        if (branchId is { } branch)
        {
            query = query.Where(l => l.BranchId == branch);
        }

        if (productId is { } product)
        {
            var listLines = db.PutawayListLines;
            query = query.Where(l => listLines.Any(x => x.ListId == l.Id && x.ProductId == product));
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var code = q.Trim().ToUpperInvariant();
            query = query.Where(l => l.Code.Contains(code));
        }

        // An export repairs before its snapshot (RepairFilteredAsync); a write in it would hold the lists until the file is done.
        if (db.Database.CurrentTransaction is null)
        {
            await RepairAsync(query, cancellationToken);
        }

        query = wanted switch
        {
            "open" => query.Where(l => l.ClosedAt == null),
            "closed" => query.Where(l => l.ClosedAt != null),
            _ => query,
        };
        return (query, null);
    }

    /// <summary>
    /// Gelenler of a location for a new list: per product and condition, what lies there, what open lists plan, what may
    /// go on a list (K2) and the shelf it would suggest (K3). With a source, only the goods the source brought.
    /// </summary>
    private async Task<List<IncomingItem>> IncomingItemsAsync(Guid branchId, DocumentRef source, CancellationToken cancellationToken)
    {
        var incoming = (await queries.IncomingAsync(branchId, source, cancellationToken))
            .Where(e => source.IsNone || e.Value.Sourced > 0)
            .ToList();
        if (incoming.Count == 0)
        {
            return [];
        }

        var planned = await queries.OpenPlannedAsync(branchId, null, cancellationToken);
        var plannedFromSource = source.IsNone ? null : await queries.OpenPlannedAsync(branchId, source, cancellationToken);
        var productIds = incoming.Select(e => e.Key.ProductId).Distinct().ToList();
        var products = await catalog.FindManyAsync(productIds, cancellationToken);
        var unitNames = await catalog.GetUnitNamesAsync([.. products.Values.Select(p => p.BaseUnitId).Distinct()], cancellationToken);
        var conditions = await db.StorageConditions.AsNoTracking().ToDictionaryAsync(c => c.Id, c => new { c.Name, c.Priority }, cancellationToken);
        var holdings = await queries.HoldingsAsync(branchId, productIds, cancellationToken);
        return [.. incoming
            .Where(e => products.ContainsKey(e.Key.ProductId))
            .Select(e =>
            {
                var product = products[e.Key.ProductId];
                var inLists = planned.GetValueOrDefault(e.Key);
                var available = PutawayRules.Available(e.Value.All, inLists);
                if (plannedFromSource is not null)
                {
                    available = PutawayRules.AvailableFromSource(e.Value.Sourced, plannedFromSource.GetValueOrDefault(e.Key), available);
                }

                var best = PutawayRules.Suggestions(holdings[e.Key.ProductId], e.Key.ConditionId).FirstOrDefault();
                return new IncomingItem(
                    product.Id,
                    product.InternalCode,
                    product.Designation,
                    product.BaseUnitId,
                    unitNames.GetValueOrDefault(product.BaseUnitId) ?? string.Empty,
                    e.Key.ConditionId,
                    conditions.GetValueOrDefault(e.Key.ConditionId)?.Name ?? string.Empty,
                    e.Value.All,
                    inLists,
                    available,
                    best?.BinId,
                    best?.Code);
            })
            .OrderBy(i => i.InternalCode, StringComparer.Ordinal)
            .ThenBy(i => conditions.GetValueOrDefault(i.ConditionId)?.Priority ?? 0)];
    }

    /// <summary>
    /// The lists as the screens show them, read in a fixed number of queries whatever their count: lines, shelvings from
    /// the ledger, what Gelenler holds in each list's scope; with <paramref name="detailed"/> also the current shelves of
    /// every line (alternatives) and its shelvings one by one.
    /// </summary>
    private async Task<List<PutawayDetail>> BuildAsync(IReadOnlyList<PutawayList> lists, bool detailed, CancellationToken cancellationToken)
    {
        if (lists.Count == 0)
        {
            return [];
        }

        var ids = lists.Select(l => l.Id).ToList();
        var lines = (await db.PutawayListLines.AsNoTracking().Where(l => ids.Contains(l.ListId)).ToListAsync(cancellationToken))
            .ToLookup(l => l.ListId);
        var shelvings = (await queries.ShelvingsAsync(ids, cancellationToken)).ToLookup(s => (s.ListId, new ProductCondition(s.ProductId, s.ConditionId)));
        var productIds = lines.SelectMany(g => g).Select(l => l.ProductId).Distinct().ToList();
        var scopes = lists.Select(ScopeOf).Distinct().ToList();
        var inScope = await queries.InScopeAsync(scopes, productIds, cancellationToken);
        var products = await catalog.FindManyAsync(productIds, cancellationToken);
        var unitNames = await catalog.GetUnitNamesAsync([.. products.Values.Select(p => p.BaseUnitId).Distinct()], cancellationToken);
        var conditions = await db.StorageConditions.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        var branchCodes = (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);
        var binIds = lines.SelectMany(g => g).Select(l => l.SuggestedBinId).OfType<Guid>()
            .Union(detailed ? shelvings.SelectMany(g => g).Select(s => s.BinId) : [])
            .Distinct().ToList();
        var bins = await db.Bins.AsNoTracking().Where(b => binIds.Contains(b.Id))
            .Select(b => new { b.Id, b.Code, b.SortKey, b.Kind, b.IsActive, b.CountLockId })
            .ToDictionaryAsync(b => b.Id, cancellationToken);
        var holdings = new Dictionary<Guid, ILookup<Guid, ShelfHolding>>();
        if (detailed)
        {
            foreach (var branch in lists.Select(l => l.BranchId).Distinct())
            {
                holdings[branch] = await queries.HoldingsAsync(branch, productIds, cancellationToken);
            }
        }

        var userIds = lists.Select(l => l.CreatedBy)
            .Concat(detailed ? shelvings.SelectMany(g => g).Select(s => s.By) : [])
            .OfType<Guid>().Distinct().ToList();
        var names = await users.FindManyAsync(userIds, cancellationToken);
        string? NameOf(Guid? id) => id is { } known && names.TryGetValue(known, out var name) ? name.FullName : null;

        return [.. lists.Select(list =>
        {
            var scope = ScopeOf(list);
            var built = lines[list.Id].OrderBy(l => l.LineNo).Select(line =>
            {
                var key = new ProductCondition(line.ProductId, line.ConditionId);
                var done = shelvings[(list.Id, key)].ToList();
                var shelved = done.Sum(s => s.Quantity);
                var held = inScope.GetValueOrDefault((scope, key));
                var product = products.GetValueOrDefault(line.ProductId);
                var stored = line.SuggestedBinId is { } binId ? bins.GetValueOrDefault(binId) : null;
                var usable = stored is { Kind: BinKind.Shelf, IsActive: true, CountLockId: null };
                var alternatives = detailed
                    ? PutawayRules.Suggestions(holdings[list.BranchId][line.ProductId], line.ConditionId)
                        .Where(o => o.BinId != line.SuggestedBinId)
                        .Take(PutawayRules.MaxAlternatives)
                        .Select(o => new PutawayShelf(o.BinId, o.Code, o.Quantity))
                        .ToList()
                    : [];
                var placements = detailed
                    ? done.Select(s => new PutawayPlacement(s.MovementId, s.BinId, bins.GetValueOrDefault(s.BinId)?.Code ?? string.Empty, s.Quantity, s.At, NameOf(s.By), s.IsReversal)).ToList()
                    : [];
                return new PutawayLine(
                    line.Id,
                    line.LineNo,
                    line.ProductId,
                    product?.InternalCode ?? string.Empty,
                    product?.Designation ?? string.Empty,
                    product?.BaseUnitId ?? Guid.Empty,
                    product is null ? string.Empty : unitNames.GetValueOrDefault(product.BaseUnitId) ?? string.Empty,
                    line.ConditionId,
                    conditions.GetValueOrDefault(line.ConditionId) ?? string.Empty,
                    line.PlannedQuantity,
                    shelved,
                    PutawayRules.Remaining(line.PlannedQuantity, shelved, held),
                    held,
                    line.SuggestedBinId,
                    stored?.Code,
                    stored?.SortKey,
                    usable,
                    alternatives,
                    placements);
            }).ToList();
            var header = new PutawayListItem(
                list.Id,
                list.Code,
                list.BranchId,
                branchCodes.GetValueOrDefault(list.BranchId) ?? string.Empty,
                new DocumentRef(list.SourceDocumentKind, list.SourceDocumentId),
                list.CreatedAt,
                NameOf(list.CreatedBy),
                list.ClosedAt is null,
                list.CloseKind,
                list.ClosedAt,
                list.CloseReason,
                built.Count,
                built.Sum(l => l.Planned),
                built.Sum(l => l.Shelved),
                built.Sum(l => l.Remaining),
                list.Note);
            return new PutawayDetail(header, built);
        })];
    }

    private static IncomingScope ScopeOf(PutawayList list) => new(list.BranchId, new DocumentRef(list.SourceDocumentKind, list.SourceDocumentId));

    /// <summary>
    /// Makes the lists' state agree with the ledger and Gelenler (K6): an open list whose lines are all shelved closes as
    /// completed, one whose remaining lines have no goods left in Gelenler closes as nothing left; a completed list a
    /// reversal brought goods back to opens again. Lists closed by a user or for nothing left stay closed. Reads the open
    /// lists of <paramref name="scope"/> and the completed ones a reversal touched since they closed (all completed ones
    /// with <paramref name="includeClosed"/>, for a single list); the change is the system's, so it names no user.
    /// </summary>
    private async Task<int> RepairAsync(IQueryable<PutawayList> scope, CancellationToken cancellationToken, bool includeClosed = false)
    {
        var candidates = await scope
            .Where(l => l.ClosedAt == null
                || (l.CloseKind == PutawayCloseKind.Completed
                    && (includeClosed || db.StockMovements.Any(m => m.DocumentKind == DocumentKind.PutawayList && m.DocumentId == l.Id
                        && m.Kind == MovementKind.Reversal && m.CreatedAt > l.ClosedAt))))
            .Select(l => new { l.Id, l.BranchId, l.SourceDocumentKind, l.SourceDocumentId, l.CloseKind })
            .ToListAsync(cancellationToken);
        if (candidates.Count == 0)
        {
            return 0;
        }

        var ids = candidates.Select(c => c.Id).ToList();
        var lines = (await db.PutawayListLines.AsNoTracking().Where(l => ids.Contains(l.ListId))
            .Select(l => new { l.ListId, l.ProductId, l.ConditionId, l.PlannedQuantity })
            .ToListAsync(cancellationToken)).ToLookup(l => l.ListId);
        var scopeOf = candidates.ToDictionary(c => c.Id, c => new IncomingScope(c.BranchId, new DocumentRef(c.SourceDocumentKind, c.SourceDocumentId)));
        var scopes = scopeOf.Values.Distinct().ToList();
        var productIds = lines.SelectMany(g => g).Select(l => l.ProductId).Distinct().ToList();

        // Gelenler first, the ledger after it: a shelving written between the two reads then counts as done, and the last
        // one completes its list instead of leaving it "nothing left", which never changes back.
        var inScope = await queries.InScopeAsync(scopes, productIds, cancellationToken);
        var shelved = await queries.ShelvedAsync(ids, cancellationToken);
        PutawayCloseKind? Repaired(Guid id, PutawayCloseKind? current) => PutawayRules.Repair(current, lines[id].Select(l =>
        {
            var key = new ProductCondition(l.ProductId, l.ConditionId);
            return new PutawayLineState(l.PlannedQuantity, shelved.GetValueOrDefault((id, key)), inScope.GetValueOrDefault((scopeOf[id], key)));
        }));

        // The other way round, a reversal between them takes the shelving back while Gelenler still reads empty: "nothing
        // left" is believed only when Gelenler, read once more, has none of the goods either.
        if (candidates.Any(c => Repaired(c.Id, c.CloseKind) == PutawayCloseKind.NothingLeft))
        {
            foreach (var (key, quantity) in await queries.InScopeAsync(scopes, productIds, cancellationToken))
            {
                inScope[key] = Math.Max(quantity, inScope.GetValueOrDefault(key));
            }
        }

        var now = clock.GetUtcNow();
        var changed = 0;
        foreach (var list in candidates)
        {
            var repaired = Repaired(list.Id, list.CloseKind);
            if (repaired == list.CloseKind)
            {
                continue;
            }

            var id = list.Id;
            changed += (list.CloseKind, repaired) switch
            {
                (null, { } kind) => await db.PutawayLists.Where(l => l.Id == id && l.ClosedAt == null).ExecuteUpdateAsync(
                    set => set.SetProperty(l => l.ClosedAt, now).SetProperty(l => l.CloseKind, kind).SetProperty(l => l.ClosedBy, (Guid?)null)
                        .SetProperty(l => l.UpdatedAt, now).SetProperty(l => l.UpdatedBy, (Guid?)null),
                    cancellationToken),
                (PutawayCloseKind.Completed, null) => await db.PutawayLists.Where(l => l.Id == id && l.CloseKind == PutawayCloseKind.Completed).ExecuteUpdateAsync(
                    set => set.SetProperty(l => l.ClosedAt, (DateTimeOffset?)null).SetProperty(l => l.CloseKind, (PutawayCloseKind?)null)
                        .SetProperty(l => l.UpdatedAt, now).SetProperty(l => l.UpdatedBy, (Guid?)null),
                    cancellationToken),
                (_, { } kind) => await db.PutawayLists.Where(l => l.Id == id && l.CloseKind == PutawayCloseKind.Completed).ExecuteUpdateAsync(
                    set => set.SetProperty(l => l.ClosedAt, now).SetProperty(l => l.CloseKind, kind)
                        .SetProperty(l => l.UpdatedAt, now).SetProperty(l => l.UpdatedBy, (Guid?)null),
                    cancellationToken),
                _ => 0,
            };
        }

        return changed;
    }

    /// <summary>
    /// Repairs one list after a posting under it that the putaway screens did not write (Geri al of a shelving, issue 15:
    /// the goods come back and a completed list opens again).
    /// </summary>
    internal Task<int> RepairListAsync(Guid id, CancellationToken cancellationToken) =>
        RepairAsync(db.PutawayLists.Where(l => l.Id == id), cancellationToken, includeClosed: true);
}
