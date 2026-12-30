using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Counts;

internal sealed partial class CountService
{
    public const int DefaultTake = 50;

    public const int MaxTake = 200;

    /// <summary>The longest look back of the uncounted shelves (ten years).</summary>
    public const int MaxOlderThanDays = 3650;

    private static readonly string[] States = ["open", "pending", "done", "cancelled", "all"];

    /// <summary>
    /// A page of the counts at the locations the caller may see: open ones by default; open counts first, the oldest on
    /// top, then the closed, the latest first. A constant number of queries whatever the page holds. Blind: no quantity.
    /// </summary>
    public async Task<(CountList? Value, OperationProblem? Problem)> ListAsync(
        Guid? branchId, string? state, string? q, Guid? binId, int? skip, int? take, CancellationToken cancellationToken)
    {
        var wanted = string.IsNullOrWhiteSpace(state) ? "open" : state.Trim().ToLowerInvariant();
        if (!States.Contains(wanted))
        {
            return (null, OperationProblem.Invalid("state", "Durum open, pending, done, cancelled ya da all olmalı."));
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
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, CountRules.NoAccessMessage));
        }

        var query = db.CountSessions.AsNoTracking().Where(c => visible.Contains(c.BranchId));
        if (branchId is { } branch)
        {
            query = query.Where(c => c.BranchId == branch);
        }

        // One shelf's counts, exactly (its last count for the start question; review 12, platform M3).
        if (binId is { } shelf)
        {
            query = query.Where(c => c.BinId == shelf);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var text = q.Trim().ToUpperInvariant();
            query = query.Where(c => c.Code.Contains(text) || db.Bins.Any(b => b.Id == c.BinId && b.Code.Contains(text)));
        }

        query = wanted switch
        {
            "open" => query.Where(c => c.Status == CountStatus.Counting || c.Status == CountStatus.PendingApproval),
            "pending" => query.Where(c => c.Status == CountStatus.PendingApproval),
            "done" => query.Where(c => c.Status == CountStatus.Approved),
            "cancelled" => query.Where(c => c.Status == CountStatus.Cancelled),
            _ => query,
        };

        var total = await query.CountAsync(cancellationToken);
        var page = await query
            .OrderBy(c => c.Status == CountStatus.Counting || c.Status == CountStatus.PendingApproval ? 0 : 1)
            .ThenBy(c => c.Status == CountStatus.Counting || c.Status == CountStatus.PendingApproval ? c.CreatedAt : (DateTimeOffset?)null)
            .ThenByDescending(c => c.ReviewedAt ?? c.CreatedAt)
            .ThenBy(c => c.Code)
            .Skip(skip ?? 0)
            .Take(take ?? DefaultTake)
            .Select(c => new HeaderRow(c, db.Bins.Where(b => b.Id == c.BinId).Select(b => new BinName(b.Code, b.Kind)).FirstOrDefault(), db.CountLines.Count(l => l.SessionId == c.Id)))
            .ToListAsync(cancellationToken);
        return (new CountList(total, await HeadersAsync(page, cancellationToken)), null);
    }

    /// <summary>A count as the counter sees it: the header, the note of a send-back, the lines entered. 403 at a location the caller may not see.</summary>
    public async Task<(CountDetail? Value, OperationProblem? Problem)> DetailAsync(Guid id, CancellationToken cancellationToken)
    {
        var (count, problem) = await VisibleAsync(id, cancellationToken);
        return problem is not null ? (null, problem) : (await DetailOfAsync(count!.Id, cancellationToken), null);
    }

    /// <summary>The counts that need someone at the locations the caller may see (issue 16's Bekleyen İşler).</summary>
    public async Task<(CountSummary? Value, OperationProblem? Problem)> SummaryAsync(Guid? branchId, CancellationToken cancellationToken)
    {
        var visible = (await access.ListAsync(cancellationToken)).Select(e => e.BranchId).ToList();
        if (branchId is { } only && !visible.Contains(only))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, CountRules.NoAccessMessage));
        }

        var staleBefore = CountRules.StaleBefore(clock.GetUtcNow());
        var open = db.CountSessions.AsNoTracking()
            .Where(c => visible.Contains(c.BranchId) && (c.Status == CountStatus.Counting || c.Status == CountStatus.PendingApproval));
        if (branchId is { } branch)
        {
            open = open.Where(c => c.BranchId == branch);
        }

        var counts = await open
            .GroupBy(c => 1)
            .Select(g => new { Open = g.Count(), Pending = g.Count(c => c.Status == CountStatus.PendingApproval), Stale = g.Count(c => c.CreatedAt < staleBefore) })
            .SingleOrDefaultAsync(cancellationToken);
        var sessions = db.CountSessions;
        var tasks = await OpenTasks(visible, branchId)
            .Select(t => sessions.Any(c => c.BinId == t.BinId && (c.Status == CountStatus.Counting || c.Status == CountStatus.PendingApproval)))
            .GroupBy(counted => 1)
            .Select(g => new { Open = g.Count(), Counted = g.Count(counted => counted) })
            .SingleOrDefaultAsync(cancellationToken);
        var rounds = await db.CountRounds.CountAsync(r => r.ClosedAt == null && visible.Contains(r.BranchId) && (branchId == null || r.BranchId == branchId), cancellationToken);
        return (
            new CountSummary(
                counts?.Open ?? 0, counts?.Pending ?? 0, counts?.Stale ?? 0, countLock.CurrentValue.BlocksEntry, tasks?.Open ?? 0, (tasks?.Open - tasks?.Counted) ?? 0, rounds),
            null);
    }

    /// <summary>
    /// The uncounted shelves of a location: active shelves with no approved count (or, with <paramref name="olderThanDays"/>,
    /// none in that many days), the stocked ones unless <paramref name="includeEmpty"/>, in the warehouse's walking order.
    /// The progress counts the stocked shelves and how many of them were ever counted, whatever the filter. One query.
    /// </summary>
    public async Task<(UncountedBinList? Value, OperationProblem? Problem)> UncountedAsync(
        Guid? branchId, int? olderThanDays, bool? includeEmpty, CancellationToken cancellationToken)
    {
        if (branchId is not { } branch || branch == Guid.Empty)
        {
            return (null, OperationProblem.Invalid("branchId", "Lokasyon seçin."));
        }

        if (olderThanDays is < 1 or > MaxOlderThanDays)
        {
            return (null, OperationProblem.Invalid("olderThanDays", $"Gün sayısı 1 ile {MaxOlderThanDays} arasında olmalı."));
        }

        if (!await access.CanViewAsync(branch, cancellationToken))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, CountRules.NoAccessMessage));
        }

        var shelves = await db.Bins.AsNoTracking()
            .Where(b => b.BranchId == branch && b.Kind == BinKind.Shelf && b.IsActive)
            .OrderBy(b => b.SortKey)
            .Select(b => new
            {
                b.Id,
                b.Code,
                HasStock = db.StockQuants.Any(q => q.BinId == b.Id && q.Quantity > 0),
                Last = db.CountSessions
                    .Where(c => c.BinId == b.Id && c.Status == CountStatus.Approved)
                    .OrderByDescending(c => c.ReviewedAt)
                    .Select(c => new { c.ReviewedAt, c.Code })
                    .FirstOrDefault(),
                Open = db.CountSessions
                    .Where(c => c.BinId == b.Id && (c.Status == CountStatus.Counting || c.Status == CountStatus.PendingApproval))
                    .Select(c => c.Code)
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        // N Istanbul days back, from the start of that day, as the report counts days (review 12, domain nit).
        var since = olderThanDays is { } days ? IstanbulDate.StartOf(IstanbulDate.Today(clock).AddDays(-days)) : (DateTimeOffset?)null;
        var items = shelves
            .Where(s => (includeEmpty == true || s.HasStock) && (s.Last is null || (since is { } limit && s.Last.ReviewedAt < limit)))
            .Select(s => new UncountedBin(s.Id, s.Code, s.HasStock, s.Last?.ReviewedAt, s.Last?.Code, s.Open))
            .ToList();
        return (new UncountedBinList(shelves.Count(s => s.HasStock), shelves.Count(s => s.HasStock && s.Last is not null), items), null);
    }

    /// <summary>A count read again by id (it exists): header and lines.</summary>
    private async Task<CountDetail> DetailOfAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await db.CountSessions.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new HeaderRow(c, db.Bins.Where(b => b.Id == c.BinId).Select(b => new BinName(b.Code, b.Kind)).FirstOrDefault(), db.CountLines.Count(l => l.SessionId == c.Id)))
            .SingleAsync(cancellationToken);
        var header = (await HeadersAsync([row], cancellationToken))[0];
        return new CountDetail(header, row.Session.ReturnNote, await LinesAsync(id, cancellationToken));
    }

    /// <summary>A count, the code and kind of what is counted, and how many lines it has, read in one query.</summary>
    private sealed record HeaderRow(CountSession Session, BinName? Bin, int LineCount);

    private sealed record BinName(string Code, BinKind Kind);

    /// <summary>The list headers: location codes and the counters' names in one call each, whatever the page holds.</summary>
    private async Task<List<CountListItem>> HeadersAsync(IReadOnlyList<HeaderRow> rows, CancellationToken cancellationToken)
    {
        var codes = (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);
        var names = await users.FindManyAsync([.. rows.Select(r => r.Session.CreatedBy).OfType<Guid>().Distinct()], cancellationToken);
        var now = clock.GetUtcNow();
        return [.. rows.Select(r => new CountListItem(
            r.Session.Id,
            r.Session.Code,
            r.Session.BranchId,
            codes.GetValueOrDefault(r.Session.BranchId, string.Empty),
            r.Session.BinId,
            r.Bin?.Code ?? string.Empty,
            r.Session.Status,
            r.Session.CreatedAt,
            r.Session.CreatedBy,
            r.Session.CreatedBy is { } by && names.TryGetValue(by, out var name) ? name.FullName : null,
            r.LineCount,
            CountRules.IsStale(r.Session.Status, r.Session.CreatedAt, now),
            r.Session.Note,
            r.Session.Status is CountStatus.Approved or CountStatus.Cancelled ? r.Session.ReviewedAt : null)
        {
            BinKind = r.Bin?.Kind ?? BinKind.Shelf,
        })];
    }

    /// <summary>The lines as entered, the newest first: cards, conditions and unit names in one call each.</summary>
    private async Task<List<CountLineInfo>> LinesAsync(Guid id, CancellationToken cancellationToken)
    {
        var lines = await db.CountLines.AsNoTracking().Where(l => l.SessionId == id)
            .OrderByDescending(l => l.CreatedAt).ThenBy(l => l.Id).ToListAsync(cancellationToken);
        if (lines.Count == 0)
        {
            return [];
        }

        var products = await catalog.FindManyAsync([.. lines.Select(l => l.ProductId).Distinct()], cancellationToken);
        var conditions = await db.StorageConditions.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        var units = await catalog.GetUnitNamesAsync([.. products.Values.Select(p => p.BaseUnitId).Distinct()], cancellationToken);
        return [.. lines.Select(l =>
        {
            var product = products.GetValueOrDefault(l.ProductId);
            var baseUnit = product?.BaseUnitId ?? Guid.Empty;
            return new CountLineInfo(
                l.Id,
                l.ProductId,
                product?.InternalCode ?? string.Empty,
                product?.Designation ?? string.Empty,
                l.ConditionId,
                conditions.GetValueOrDefault(l.ConditionId, string.Empty),
                l.Quantity,
                baseUnit,
                units.GetValueOrDefault(baseUnit, string.Empty),
                l.EnteredUnitId,
                l.EnteredQuantity);
        })];
    }
}
