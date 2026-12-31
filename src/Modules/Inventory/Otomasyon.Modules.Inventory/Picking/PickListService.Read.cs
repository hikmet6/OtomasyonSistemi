using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Picking;

internal sealed partial class PickListService
{
    public const int DefaultTake = 50;

    public const int MaxTake = 200;

    private static readonly string[] States = ["open", "closed", "all"];

    /// <summary>What is asked of the lists; an empty part is not filtered, the state is open when empty.</summary>
    internal sealed record Filter(Guid? BranchId, string? State, Guid? OrderId, string? Q, int? Skip, int? Take);

    /// <summary>The filtered lists at the locations the caller may see, a page of them: the open ones of an urgent order first (T2-08, K10), then the newest.</summary>
    public async Task<(PickListPage? Value, OperationProblem? Problem)> ListAsync(Filter filter, CancellationToken cancellationToken)
    {
        var (query, problem) = await FilteredAsync(filter, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        var total = await query!.CountAsync(cancellationToken);
        var urgent = PickSources.Urgent(db);
        var page = await query!
            .OrderByDescending(l => l.ClosedAt == null && urgent.Contains(l.SourceDocumentId)).ThenByDescending(l => l.CreatedAt).ThenByDescending(l => l.Code)
            .Skip(filter.Skip ?? 0).Take(filter.Take ?? DefaultTake)
            .ToListAsync(cancellationToken);
        return (new PickListPage(total, [.. (await BuildAsync(page, detailed: false, cancellationToken)).Select(v => v.Header)]), null);
    }

    /// <summary>Ayrıntılı Liste: the lines of the filtered lists, a page of them in the lists' order, with each line's list.</summary>
    public async Task<(PickListLinePage? Value, OperationProblem? Problem)> LinesAsync(Filter filter, CancellationToken cancellationToken)
    {
        var (query, problem) = await FilteredAsync(filter, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        var urgent = PickSources.Urgent(db);
        var lines =
            from line in db.PickListLines.AsNoTracking()
            join list in query! on line.ListId equals list.Id
            select new { line.ListId, Urgent = list.ClosedAt == null && urgent.Contains(list.SourceDocumentId), list.CreatedAt, list.Code, line.LineNo };
        var total = await lines.CountAsync(cancellationToken);
        var keys = await lines
            .OrderByDescending(x => x.Urgent).ThenByDescending(x => x.CreatedAt).ThenByDescending(x => x.Code).ThenBy(x => x.LineNo)
            .Skip(filter.Skip ?? 0).Take(filter.Take ?? DefaultTake)
            .ToListAsync(cancellationToken);
        var listIds = keys.Select(k => k.ListId).Distinct().ToList();
        var lists = await db.PickLists.AsNoTracking().Where(l => listIds.Contains(l.Id)).ToListAsync(cancellationToken);
        var views = (await BuildAsync(lists, detailed: false, cancellationToken)).ToDictionary(v => v.Header.Id);
        return (new PickListLinePage(total, [.. keys.Select(k =>
        {
            var header = views[k.ListId].Header;
            var line = views[k.ListId].Lines.Single(l => l.LineNo == k.LineNo);
            return new PickListLineRow(
                header.Id, header.Code, header.BranchId, header.BranchCode, header.IsOpen, header.CloseKind, header.CreatedAt, header.SourceCode, header.PartyName,
                line.ProductId, line.InternalCode, line.Designation, line.ConditionName, line.SuggestedBinCode, line.Planned, line.Picked, line.Remaining)
            { SourceDocument = header.SourceDocument, Order = header.Order, Priority = header.Priority };
        })]), null);
    }

    /// <summary>A list with its lines, what lies at their shelves now and what was picked; 403 at a location the caller may not see.</summary>
    public async Task<(PickListDetail? Value, OperationProblem? Problem)> DetailAsync(Guid id, CancellationToken cancellationToken)
    {
        var (_, problem) = await VisibleAsync(id, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        await RepairListAsync(id, cancellationToken);
        return (await ReadDetailAsync(id, cancellationToken), null);
    }

    /// <summary>The detail of a list whose state was repaired.</summary>
    private async Task<PickListDetail> ReadDetailAsync(Guid id, CancellationToken cancellationToken)
    {
        var list = await db.PickLists.AsNoTracking().SingleAsync(l => l.Id == id, cancellationToken);
        var detail = (await BuildAsync([list], detailed: true, cancellationToken))[0];
        return detail with { CanPick = await access.CanOperateAsync(list.BranchId, cancellationToken) && await operations.MayAsync(PickListPermissions.Execute) };
    }

    /// <summary>The checked filter of the lists and their lines, the open lists in it repaired.</summary>
    private async Task<(IQueryable<PickList>? Query, OperationProblem? Problem)> FilteredAsync(Filter filter, CancellationToken cancellationToken)
    {
        var wanted = string.IsNullOrWhiteSpace(filter.State) ? "open" : filter.State.Trim().ToLowerInvariant();
        if (!States.Contains(wanted))
        {
            return (null, OperationProblem.Invalid("state", "Durum open, closed ya da all olmalı."));
        }

        if (filter.Skip < 0)
        {
            return (null, OperationProblem.Invalid("skip", "Atlanacak satır sayısı eksi olamaz."));
        }

        if (filter.Take is < 1 or > MaxTake)
        {
            return (null, OperationProblem.Invalid("take", $"Bir sayfada 1 ile {MaxTake} arası satır istenebilir."));
        }

        var visible = (await access.ListAsync(cancellationToken)).Select(e => e.BranchId).ToList();
        if (filter.BranchId is { } only && !visible.Contains(only))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, NoAccessMessage));
        }

        var query = db.PickLists.AsNoTracking().Where(l => visible.Contains(l.BranchId));
        if (filter.BranchId is { } branch)
        {
            query = query.Where(l => l.BranchId == branch);
        }

        if (filter.OrderId is { } order)
        {
            query = query.Where(l => l.SourceDocumentId == order);
        }

        if (!string.IsNullOrWhiteSpace(filter.Q))
        {
            query = PickSources.WithCode(db, query, filter.Q.Trim().ToUpperInvariant());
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

    /// <summary>Puts the states of the filtered lists right, for an export that reads them in a snapshot afterwards.</summary>
    internal async Task<OperationProblem?> RepairFilteredAsync(Filter filter, CancellationToken cancellationToken) =>
        (await FilteredAsync(filter, cancellationToken)).Problem;

    /// <summary>
    /// The lists as the screens show them, read in a fixed number of queries whatever their count; with
    /// <paramref name="detailed"/> (one list) also what lies at the suggested shelves now, the places to go instead, and the
    /// pickings one by one.
    /// </summary>
    private async Task<List<PickListDetail>> BuildAsync(IReadOnlyList<PickList> lists, bool detailed, CancellationToken cancellationToken)
    {
        if (lists.Count == 0)
        {
            return [];
        }

        var ids = lists.Select(l => l.Id).ToList();
        var lines = (await db.PickListLines.AsNoTracking().Where(l => ids.Contains(l.ListId)).ToListAsync(cancellationToken)).ToLookup(l => l.ListId);
        var all = lines.SelectMany(g => g).ToList();
        var sources = await PickSources.ReadAsync(db, [.. lists.Select(SourceOf)], cancellationToken);
        var picked = await PickedAsync(db, ids, cancellationToken);
        var products = await catalog.FindManyAsync([.. all.Select(l => l.ProductId).Distinct()], cancellationToken);
        var unitNames = await catalog.GetUnitNamesAsync([.. products.Values.Select(p => p.BaseUnitId).Distinct()], cancellationToken);
        var brands = await catalog.GetBrandNamesAsync([.. products.Values.Select(p => p.BrandId).Distinct()], cancellationToken);
        var conditions = await db.StorageConditions.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        var branchCodes = (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);
        var parts = detailed ? await PartsAsync(all, cancellationToken) : [];
        var misses = (detailed ? await MissesAsync(ids, cancellationToken) : []).ToLookup(m => m.LineId);
        var partyNames = await parties.FindManyAsync([.. sources.Values.Select(s => s.PartyId).OfType<Guid>().Distinct()], cancellationToken);
        var binIds = all.Select(l => l.SuggestedBinId).OfType<Guid>().Union(parts.Values.SelectMany(p => p).Select(p => p.BinId)).ToList();
        var bins = await db.Bins.AsNoTracking().Where(b => binIds.Contains(b.Id)).Select(b => new { b.Id, b.Code, b.SortKey }).ToDictionaryAsync(b => b.Id, cancellationToken);
        var batchIds = all.Select(l => l.BatchId).OfType<Guid>().Union(parts.Values.SelectMany(p => p).Select(p => p.BatchId)).ToList();
        var batches = await BatchesAsync(batchIds, cancellationToken);
        var names = await users.FindManyAsync(
            [
                .. lists.Select(l => l.CreatedBy).Concat(parts.Values.SelectMany(p => p).Select(p => p.By))
                    .Concat(misses.SelectMany(m => m).Select(m => m.By)).OfType<Guid>().Distinct(),
            ],
            cancellationToken);
        string? NameOf(Guid? id) => id is { } known && names.TryGetValue(known, out var name) ? name.FullName : null;
        var seen = sources.Values.Any(s => s.Order is not null) ? (await access.ListAsync(cancellationToken)).Select(e => e.BranchId).ToHashSet() : [];

        var views = new List<PickListDetail>(lists.Count);
        foreach (var list in lists)
        {
            var source = sources.GetValueOrDefault(SourceOf(list));
            decimal TakeableOf(Guid productId) => source?.Takeable.GetValueOrDefault(productId) ?? 0m;
            var states = lines[list.Id].OrderBy(l => l.LineNo)
                .Select(l => (Line: l, Remaining: PickRules.Remaining(l.PlannedQuantity, picked.GetValueOrDefault(l.Id), TakeableOf(l.ProductId)))).ToList();
            var setAside = misses.SelectMany(g => g).Where(m => m.IsTaskOpen).ToLookup(m => m.LineId, m => m.BinId);
            var places = detailed ? await PlacesAsync(list.BranchId, states, setAside, conditions, cancellationToken) : [];
            var built = states.Select(state =>
            {
                var line = state.Line;
                var product = products.GetValueOrDefault(line.ProductId);
                var bin = line.SuggestedBinId is { } binId ? bins.GetValueOrDefault(binId) : null;
                var batch = line.BatchId is { } batchId ? batches.GetValueOrDefault(batchId) : null;
                var place = places.GetValueOrDefault(line.Id) ?? new Places(0m, [], false, false);
                return new PickListLineInfo(
                    line.Id,
                    line.LineNo,
                    line.ProductId,
                    product?.InternalCode ?? string.Empty,
                    product?.Designation ?? string.Empty,
                    product is null ? null : brands.GetValueOrDefault(product.BrandId),
                    product?.BaseUnitId ?? Guid.Empty,
                    product is null ? string.Empty : unitNames.GetValueOrDefault(product.BaseUnitId) ?? string.Empty,
                    line.ConditionId,
                    conditions.GetValueOrDefault(line.ConditionId) ?? string.Empty,
                    line.BatchId,
                    batch?.ReceiptDate,
                    batch?.LotNo,
                    line.SuggestedBinId,
                    bin?.Code,
                    bin?.SortKey,
                    line.PlannedQuantity,
                    picked.GetValueOrDefault(line.Id),
                    state.Remaining,
                    place.OnSuggested,
                    place.Current,
                    [.. (parts.GetValueOrDefault(line.Id) ?? []).Select(p => new PickedPart(
                        p.MovementId, p.BinId, bins.GetValueOrDefault(p.BinId)?.Code ?? string.Empty,
                        batches.GetValueOrDefault(p.BatchId)?.ReceiptDate ?? default, batches.GetValueOrDefault(p.BatchId)?.LotNo,
                        conditions.GetValueOrDefault(p.ConditionId) ?? string.Empty, p.Quantity, p.At, NameOf(p.By), p.IsReversed))])
                {
                    BaseUnitAllowsFraction = product?.BaseUnitAllowsFraction == true,
                    SuggestedCountPending = place.CountPending,
                    SuggestedSetAside = place.SetAside,
                    Misses = [.. misses[line.Id].Select(m => new ShelfMissInfo(
                        m.Id, m.BinId, m.BinCode, ShelfMissRules.IsShort(m.Picked), m.Missing, m.At, NameOf(m.By), m.IsTaskOpen, m.CloseKind, m.CountCode))],
                };
            }).ToList();
            var header = new PickListItem(
                list.Id,
                list.Code,
                list.BranchId,
                branchCodes.GetValueOrDefault(list.BranchId) ?? string.Empty,
                SourceOf(list),
                source?.Code ?? string.Empty,
                source?.PartyId is { } partyId ? partyNames.GetValueOrDefault(partyId)?.Name ?? string.Empty
                    : source?.TargetBranchId is { } target ? "→ " + branchCodes.GetValueOrDefault(target)
                    : string.Empty,
                source?.DeliveryDate,
                source?.Priority ?? OrderPriority.Normal,
                list.CreatedAt,
                NameOf(list.CreatedBy),
                list.ClosedAt is null,
                list.CloseKind,
                list.ClosedAt,
                list.CloseReason,
                built.Count,
                built.Sum(l => l.Planned),
                built.Sum(l => l.Picked),
                // Two lines of a product share what the order still takes of it.
                built.GroupBy(l => l.ProductId).Sum(g => Math.Min(g.Sum(l => l.Remaining), TakeableOf(g.Key))),
                list.Note)
            {
                TargetBranchId = source?.TargetBranchId,
                Order = source?.Order is { } order ? order with { CanOpen = seen.Contains(source.TargetBranchId!.Value) } : null,
            };
            views.Add(new PickListDetail(header, built, CanPick: false));
        }

        return views;
    }

    /// <summary>What a line's suggested shelf holds now, the places to go instead, and whether that shelf waits for a count and this line asked for it.</summary>
    private sealed record Places(decimal OnSuggested, IReadOnlyList<PickPlace> Current, bool CountPending, bool SetAside);

    /// <summary>
    /// What lies at each line's suggested shelf now (its product in its condition) and, where that does not cover what is
    /// left, the shelf is in a count or it waits for one (T2-05, K8), the places that do, best first. What the other lines
    /// take from their own shelves is set aside first, so two lines are not sent for the same goods. A line is never sent to
    /// a shelf it marked (<paramref name="setAside"/>) while the count is still to come, so the line that marked the most
    /// shelves chooses first; lines that marked as many keep their order.
    /// </summary>
    private async Task<Dictionary<Guid, Places>> PlacesAsync(
        Guid branchId, IReadOnlyList<(PickListLine Line, decimal Remaining)> lines, ILookup<Guid, Guid> setAside, IReadOnlyDictionary<Guid, string> conditions,
        CancellationToken cancellationToken)
    {
        var places = new Dictionary<Guid, Places>();
        var short_ = new List<(PickListLine Line, decimal Remaining, List<PickCandidate> Pool)>();
        var shelves = await picker.OnShelvesAsync(branchId, [.. lines.Select(l => l.Line.ProductId).Distinct()], cancellationToken);
        var suggested = lines.Select(l => l.Line.SuggestedBinId).OfType<Guid>().Distinct().ToList();
        var pending = await db.CountTasks.Where(t => suggested.Contains(t.BinId) && t.ClosedAt == null).Select(t => t.BinId).ToHashSetAsync(cancellationToken);
        foreach (var product in lines.GroupBy(l => l.Line.ProductId))
        {
            var pool = PickOrder.Sort(shelves[product.Key].Where(g => !g.InCount).Select(g => g.Candidate), branchId).ToList();
            foreach (var (line, remaining) in product)
            {
                bool AtSuggested(PickCandidate c) => c.BinId == line.SuggestedBinId && c.ConditionId == line.ConditionId;
                var onSuggested = shelves[product.Key].Select(g => g.Candidate).Where(AtSuggested).Sum(c => c.Quantity);
                var waits = line.SuggestedBinId is { } bin && pending.Contains(bin);
                places[line.Id] = new Places(onSuggested, [], waits, waits && setAside[line.Id].Contains(line.SuggestedBinId!.Value));
                if (remaining <= 0)
                {
                    continue;
                }

                var own = pool.Where(AtSuggested).OrderBy(c => c.BatchId == line.BatchId ? 0 : 1).ToList();
                if (!waits && own.Sum(c => c.Quantity) >= remaining)
                {
                    Take(pool, PickOrder.Allocate(own, remaining));
                }
                else
                {
                    short_.Add((line, remaining, pool));
                }
            }
        }

        var batches = await BatchesAsync([.. short_.SelectMany(s => s.Pool).Select(c => c.BatchId).Distinct()], cancellationToken);
        foreach (var (line, remaining, pool) in short_.OrderByDescending(s => setAside[s.Line.Id].Distinct().Count()))
        {
            var taken = PickOrder.Allocate([.. pool.Where(c => !setAside[line.Id].Contains(c.BinId))], remaining);
            places[line.Id] = places[line.Id] with
            {
                Current = [.. taken.Select(p => new PickPlace(
                    p.Candidate.BinId, p.Candidate.BinCode, p.Candidate.BatchId, p.Candidate.ReceiptDate, batches.GetValueOrDefault(p.Candidate.BatchId)?.LotNo,
                    p.Candidate.ConditionId, conditions.GetValueOrDefault(p.Candidate.ConditionId) ?? string.Empty, p.Take, p.Candidate.Quantity))],
            };
            Take(pool, taken);
        }

        return places;

        static void Take(List<PickCandidate> pool, IReadOnlyList<Pick> taken)
        {
            foreach (var pick in taken)
            {
                var at = pool.FindIndex(c => c.QuantId == pick.Candidate.QuantId);
                pool[at] = pool[at] with { Quantity = pool[at].Quantity - pick.Take };
            }
        }
    }

    /// <summary>A part of a picking for one list line, from the ledger.</summary>
    private sealed record Part(Guid MovementId, Guid BinId, Guid BatchId, Guid ConditionId, decimal Quantity, DateTimeOffset At, Guid? By, bool IsReversed);

    /// <summary>
    /// What the pickings took for each line. The ledger's lines of a movement stand in the list's line order, so each
    /// line's quantity is counted off them in turn.
    /// </summary>
    private async Task<Dictionary<Guid, List<Part>>> PartsAsync(IReadOnlyList<PickListLine> lines, CancellationToken cancellationToken)
    {
        var lineOf = lines.ToDictionary(l => l.Id);
        var ids = lineOf.Keys.ToList();
        var picks = await db.PickListPicks.AsNoTracking().Where(p => ids.Contains(p.LineId)).ToListAsync(cancellationToken);
        var movementIds = picks.Select(p => p.MovementId).Distinct().ToList();
        var ledger = (await (
            from l in db.StockMovementLines.AsNoTracking()
            join m in db.StockMovements on l.MovementId equals m.Id
            where movementIds.Contains(m.Id)
            orderby m.CreatedAt, l.LineNo
            select new { l.MovementId, l.ProductId, l.FromBinId, l.BatchId, l.FromConditionId, l.Quantity, m.CreatedAt, m.CreatedBy, Reversed = db.StockMovements.Any(r => r.ReversesMovementId == m.Id) })
            .ToListAsync(cancellationToken)).ToLookup(l => (l.MovementId, l.ProductId));
        var parts = new Dictionary<Guid, List<Part>>();
        foreach (var movement in picks.GroupBy(p => (p.MovementId, lineOf[p.LineId].ProductId)))
        {
            var written = ledger[movement.Key].Select(l => (Line: l, Left: l.Quantity)).ToList();
            var at = 0;
            foreach (var pick in movement.OrderBy(p => lineOf[p.LineId].LineNo))
            {
                var left = pick.Quantity;
                while (left > 0 && at < written.Count)
                {
                    var (line, there) = written[at];
                    var take = Math.Min(left, there);
                    if (!parts.TryGetValue(pick.LineId, out var list))
                    {
                        parts[pick.LineId] = list = [];
                    }

                    list.Add(new Part(line.MovementId, line.FromBinId ?? Guid.Empty, line.BatchId, line.FromConditionId ?? Guid.Empty, take, line.CreatedAt, line.CreatedBy, line.Reversed));
                    left -= take;
                    written[at] = (line, there - take);
                    if (there == take)
                    {
                        at++;
                    }
                }
            }
        }

        return parts.ToDictionary(p => p.Key, p => p.Value.OrderBy(x => x.At).ToList());
    }

    private sealed record BatchName(DateOnly ReceiptDate, string? LotNo);

    private async Task<Dictionary<Guid, BatchName>> BatchesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.Batches.AsNoTracking().Where(b => ids.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => new BatchName(b.ReceiptDate, b.LotNo), cancellationToken);

    private static DocumentRef SourceOf(PickList list) => new(list.SourceDocumentKind, list.SourceDocumentId);

    /// <summary>
    /// Makes the lists' state agree with the ledger and their source (K10): an open list whose lines are all picked closes as
    /// completed, one whose source ended or takes nothing more closes as done; a completed list opens again when a picking of
    /// it was undone, and so does one its source ended when <paramref name="pickUndone"/> says that just happened, unless the
    /// source has another open list. Lists closed by hand stay closed. Reads the open lists of <paramref name="scope"/>, and
    /// the closed ones only with <paramref name="includeClosed"/>; the change is the system's, so it names no user.
    /// </summary>
    private async Task RepairAsync(IQueryable<PickList> scope, CancellationToken cancellationToken, bool includeClosed = false, bool pickUndone = false)
    {
        var candidates = await scope
            .Where(l => l.ClosedAt == null
                || (includeClosed && l.CloseKind == PickCloseKind.Completed)
                || (pickUndone && l.CloseKind == PickCloseKind.SourceDone))
            .Select(l => new { l.Id, l.SourceDocumentKind, l.SourceDocumentId, l.CloseKind })
            .ToListAsync(cancellationToken);
        if (candidates.Count == 0)
        {
            return;
        }

        var ids = candidates.Select(c => c.Id).ToList();
        var lines = (await db.PickListLines.AsNoTracking().Where(l => ids.Contains(l.ListId))
            .Select(l => new { l.ListId, l.Id, l.ProductId, l.PlannedQuantity })
            .ToListAsync(cancellationToken)).ToLookup(l => l.ListId);
        var documents = candidates.ToDictionary(c => c.Id, c => new DocumentRef(c.SourceDocumentKind, c.SourceDocumentId));

        // The source first, the pickings after it: one written between the two reads then counts as picked.
        var sources = await PickSources.ReadAsync(db, documents.Values, cancellationToken);
        var picked = await PickedAsync(db, ids, cancellationToken);
        PickCloseKind? Repaired(Guid id, PickCloseKind? current)
        {
            var source = sources.GetValueOrDefault(documents[id]);
            return PickRules.Repair(
                current,
                [.. lines[id].Select(l => new PickLineState(l.PlannedQuantity, picked.GetValueOrDefault(l.Id), source?.Takeable.GetValueOrDefault(l.ProductId) ?? 0m))],
                source?.IsOpen ?? false,
                pickUndone);
        }

        // The other way round, one undone between them is gone from the lines while the order still seemed to hold it: that
        // the source takes nothing more is believed only when a second read says so too.
        if (candidates.Any(c => Repaired(c.Id, c.CloseKind) == PickCloseKind.SourceDone))
        {
            sources = await PickSources.ReadAsync(db, documents.Values, cancellationToken);
        }

        var now = clock.GetUtcNow();
        foreach (var list in candidates)
        {
            var repaired = Repaired(list.Id, list.CloseKind);
            if (repaired == list.CloseKind)
            {
                continue;
            }

            if (repaired is { } kind)
            {
                await CloseAsync(db.PickLists.Where(l => l.Id == list.Id && l.CloseKind == list.CloseKind), kind, now, cancellationToken);
            }
            else
            {
                await ReopenAsync(list.Id, now, cancellationToken);
            }
        }
    }

    /// <summary>The system's own closing: it names no user and no reason.</summary>
    private static Task<int> CloseAsync(IQueryable<PickList> lists, PickCloseKind kind, DateTimeOffset now, CancellationToken cancellationToken) =>
        lists.ExecuteUpdateAsync(
            set => set.SetProperty(l => l.ClosedAt, now).SetProperty(l => l.CloseKind, kind).SetProperty(l => l.ClosedBy, (Guid?)null)
                .SetProperty(l => l.UpdatedAt, now).SetProperty(l => l.UpdatedBy, (Guid?)null),
            cancellationToken);

    private async Task ReopenAsync(Guid id, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var lists = db.PickLists;
        try
        {
            await lists
                .Where(l => l.Id == id && (l.CloseKind == PickCloseKind.Completed || l.CloseKind == PickCloseKind.SourceDone)
                    && !lists.Any(o => o.ClosedAt == null && o.SourceDocumentKind == l.SourceDocumentKind && o.SourceDocumentId == l.SourceDocumentId))
                .ExecuteUpdateAsync(
                    set => set.SetProperty(l => l.ClosedAt, (DateTimeOffset?)null).SetProperty(l => l.CloseKind, (PickCloseKind?)null)
                        .SetProperty(l => l.UpdatedAt, now).SetProperty(l => l.UpdatedBy, (Guid?)null),
                    cancellationToken);
        }
        catch (SqlException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            // Another list of the source opened meanwhile: this one stays closed.
        }
    }

    /// <summary>Repairs one list, whatever the system closed it for.</summary>
    private Task RepairListAsync(Guid id, CancellationToken cancellationToken) =>
        RepairAsync(db.PickLists.Where(l => l.Id == id), cancellationToken, includeClosed: true);

    /// <summary>
    /// Repairs the lists of a source after one of its movements was reversed (K10): the lists the movement picked for may
    /// open again; the others of the source follow what it now takes.
    /// </summary>
    internal async Task RepairAfterReversalAsync(Guid sourceId, Guid movementId, CancellationToken cancellationToken)
    {
        var picks = db.PickListPicks;
        await RepairAsync(db.PickLists.Where(l => picks.Any(p => p.ListId == l.Id && p.MovementId == movementId)), cancellationToken, includeClosed: true, pickUndone: true);
        await RepairAsync(db.PickLists.Where(l => l.SourceDocumentId == sourceId), cancellationToken);
    }
}
