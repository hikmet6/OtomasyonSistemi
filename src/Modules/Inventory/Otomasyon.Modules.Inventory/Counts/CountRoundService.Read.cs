using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Counts;

internal sealed partial class CountRoundService
{
    public const int DefaultTake = 50;

    public const int MaxTake = 200;

    /// <summary>The count that says where a place stands.</summary>
    private sealed record PlaceCount(Guid Id, string Code, Guid? CreatedBy, CountStatus Status, DateTimeOffset? SubmittedAt);

    /// <summary>A place of a full count, open or ended.</summary>
    private sealed record Place(Guid BinId, string BinCode, BinKind Kind, CountRoundPlaceState State, PlaceCount? Count);

    /// <summary>The full counts of the locations the caller may see, a page of them: the open ones first, then the newest.</summary>
    public async Task<(CountRoundPage? Value, OperationProblem? Problem)> ListAsync(Guid? branchId, int? skip, int? take, CancellationToken cancellationToken)
    {
        if (skip < 0)
        {
            return (null, OperationProblem.Invalid("skip", "Atlanacak satır sayısı eksi olamaz."));
        }

        if (take is < 1 or > MaxTake)
        {
            return (null, OperationProblem.Invalid("take", $"Bir sayfada 1 ile {MaxTake} arası satır istenebilir."));
        }

        var visible = (await access.ListAsync(cancellationToken)).Select(e => e.BranchId).ToList();
        if (branchId is { } only)
        {
            if (!visible.Contains(only))
            {
                return (null, new OperationProblem(StatusCodes.Status403Forbidden, CountRules.NoAccessMessage));
            }

            visible = [only];
        }

        var query = db.CountRounds.AsNoTracking().Where(r => visible.Contains(r.BranchId));
        var total = await query.CountAsync(cancellationToken);
        var page = await query
            .OrderBy(r => r.ClosedAt == null ? 0 : 1).ThenByDescending(r => r.CreatedAt).ThenByDescending(r => r.Code)
            .Skip(skip ?? 0).Take(take ?? DefaultTake)
            .ToListAsync(cancellationToken);
        return (new CountRoundPage(total, await HeadersAsync(page, await ProgressAsync(page, cancellationToken), cancellationToken)), null);
    }

    /// <summary>A full count with all its places; 404 without one, 403 at a location the caller may not see.</summary>
    public async Task<CountRoundOutcome> ReadAsync(Guid id, CancellationToken cancellationToken)
    {
        var (round, problem) = await VisibleAsync(id, cancellationToken);
        return problem is not null ? problem : new CountRoundOutcome(await ReadDetailAsync(round!, cancellationToken), null);
    }

    private async Task<(CountRound? Round, OperationProblem? Problem)> VisibleAsync(Guid id, CancellationToken cancellationToken)
    {
        var round = await db.CountRounds.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        return round is null ? (null, new OperationProblem(StatusCodes.Status404NotFound, CountRoundRules.NotFoundMessage))
            : await access.CanViewAsync(round.BranchId, cancellationToken) ? (round, null)
            : (null, new OperationProblem(StatusCodes.Status403Forbidden, CountRules.NoAccessMessage));
    }

    private async Task<CountRoundDetail> ReadDetailAsync(CountRound round, CancellationToken cancellationToken)
    {
        var places = round.ClosedAt is null
            ? [.. (await OpenPlacesAsync([round.Id], cancellationToken))[round.Id]]
            : await EndedPlacesAsync(round.Id, cancellationToken);
        var progress = new Dictionary<Guid, (int, int)> { [round.Id] = (places.Count, places.Count(p => CountRoundRules.IsFinished(p.State))) };
        var header = (await HeadersAsync([round], progress, cancellationToken))[0];
        var branch = await branches.FindAsync(round.BranchId, cancellationToken);
        var names = await users.FindManyAsync([.. places.Select(p => p.Count?.CreatedBy).OfType<Guid>().Distinct()], cancellationToken);
        return new CountRoundDetail(header, branch?.Name ?? header.BranchCode, [.. places.Select(p => new CountRoundPlace(
            p.BinId, p.BinCode, p.Kind, p.State, p.Count?.CreatedBy is { } by ? names.GetValueOrDefault(by)?.FullName : null, p.Count?.Id, p.Count?.Code))])
        {
            CanOperate = await access.CanOperateAsync(round.BranchId, cancellationToken),
        };
    }

    /// <summary>
    /// The places of open full counts as they stand now (K8, K9): the location's active shelves, the empty ones too, then Gelenler and
    /// Hasarlı; a shelf made passive stays when it was counted since. One query, whatever the location holds.
    /// </summary>
    private async Task<ILookup<Guid, Place>> OpenPlacesAsync(IReadOnlyCollection<Guid> roundIds, CancellationToken cancellationToken)
    {
        IQueryable<CountSession> counts = db.CountSessions;
        var rows = await (
            from round in db.CountRounds.AsNoTracking()
            where roundIds.Contains(round.Id)
            join bin in db.Bins.AsNoTracking() on round.BranchId equals bin.BranchId
            let open = counts
                .Where(c => c.BinId == bin.Id && (c.Status == CountStatus.Counting || c.Status == CountStatus.PendingApproval))
                .Select(c => new PlaceCount(c.Id, c.Code, c.CreatedBy, c.Status, c.SubmittedAt))
                .FirstOrDefault()
            let counted = counts
                .Where(c => c.BinId == bin.Id && c.Status == CountStatus.Approved && c.SubmittedAt >= round.CreatedAt)
                .OrderByDescending(c => c.ReviewedAt)
                .Select(c => new PlaceCount(c.Id, c.Code, c.CreatedBy, c.Status, c.SubmittedAt))
                .FirstOrDefault()
            where (bin.Kind == BinKind.Shelf && bin.IsActive) || bin.Kind == BinKind.Incoming || bin.Kind == BinKind.Damaged
                || counts.Any(c => c.BinId == bin.Id && c.Status == CountStatus.Approved && c.SubmittedAt >= round.CreatedAt)
            orderby bin.Kind == BinKind.Shelf ? 0 : bin.Kind == BinKind.Incoming ? 1 : 2, bin.SortKey, bin.Code
            select new { round.Id, round.CreatedAt, BinId = bin.Id, bin.Code, bin.Kind, Open = open, Counted = counted })
            .ToListAsync(cancellationToken);
        return rows.ToLookup(
            r => r.Id,
            r => new Place(r.BinId, r.Code, r.Kind, CountRoundRules.StateOf(r.Open?.Status, r.Open?.SubmittedAt, r.Counted is not null, r.CreatedAt), r.Open ?? r.Counted));
    }

    /// <summary>The places of an ended one, as they were written down when it ended (K11).</summary>
    private async Task<List<Place>> EndedPlacesAsync(Guid roundId, CancellationToken cancellationToken)
    {
        var rows = await (
            from shelf in db.CountRoundShelves.AsNoTracking()
            where shelf.RoundId == roundId
            join count in db.CountSessions.AsNoTracking() on shelf.CountId equals (Guid?)count.Id into found
            from count in found.DefaultIfEmpty()
            select new
            {
                shelf.BinId, shelf.BinCode, Count = count == null ? null : new PlaceCount(count.Id, count.Code, count.CreatedBy, count.Status, count.SubmittedAt),
            })
            .ToListAsync(cancellationToken);
        // The codes of the areas are fixed, and no shelf may have one of them.
        return [.. rows
            .Select(r => new Place(
                r.BinId, r.BinCode,
                r.BinCode == BinAreas.IncomingCode ? BinKind.Incoming : r.BinCode == BinAreas.DamagedCode ? BinKind.Damaged : BinKind.Shelf,
                r.Count is null ? CountRoundPlaceState.NotCounted : CountRoundPlaceState.Counted, r.Count))
            .OrderBy(p => p.Kind == BinKind.Shelf ? 0 : p.Kind == BinKind.Incoming ? 1 : 2).ThenBy(p => p.BinCode, NaturalCode.Comparer)];
    }

    /// <summary>How many places each has and how many of them were counted: of the open ones now, of the ended ones as written down.</summary>
    private async Task<Dictionary<Guid, (int Places, int Finished)>> ProgressAsync(IReadOnlyList<CountRound> rounds, CancellationToken cancellationToken)
    {
        var progress = new Dictionary<Guid, (int, int)>(rounds.Count);
        Guid[] open = [.. rounds.Where(r => r.ClosedAt is null).Select(r => r.Id)], ended = [.. rounds.Where(r => r.ClosedAt is not null).Select(r => r.Id)];
        if (open.Length > 0)
        {
            foreach (var places in await OpenPlacesAsync(open, cancellationToken))
            {
                progress[places.Key] = (places.Count(), places.Count(p => CountRoundRules.IsFinished(p.State)));
            }
        }

        if (ended.Length > 0)
        {
            foreach (var round in await db.CountRoundShelves.Where(s => ended.Contains(s.RoundId)).GroupBy(s => s.RoundId)
                .Select(g => new { g.Key, Places = g.Count(), Finished = g.Count(s => s.CountId != null) }).ToListAsync(cancellationToken))
            {
                progress[round.Key] = (round.Places, round.Finished);
            }
        }

        return progress;
    }

    private async Task<List<CountRoundItem>> HeadersAsync(
        IReadOnlyList<CountRound> rounds, Dictionary<Guid, (int Places, int Finished)> progress, CancellationToken cancellationToken)
    {
        var codes = (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);
        var names = await users.FindManyAsync([.. rounds.SelectMany(r => new[] { r.CreatedBy, r.ClosedBy }).OfType<Guid>().Distinct()], cancellationToken);
        string? NameOf(Guid? id) => id is { } one ? names.GetValueOrDefault(one)?.FullName : null;
        return [.. rounds.Select(r =>
        {
            var (places, finished) = progress.GetValueOrDefault(r.Id);
            return new CountRoundItem(
                r.Id, r.Code, r.BranchId, codes.GetValueOrDefault(r.BranchId) ?? string.Empty, r.CreatedAt, NameOf(r.CreatedBy), r.ClosedAt, NameOf(r.ClosedBy),
                r.Note, places, finished);
        })];
    }
}
