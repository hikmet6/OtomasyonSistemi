using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Picking;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Counts;

/// <summary>What an operation on a full count answers: it as it stands, or why nothing was written.</summary>
internal sealed record CountRoundOutcome(CountRoundDetail? Round, OperationProblem? Problem, bool Created = false)
{
    public static implicit operator CountRoundOutcome(OperationProblem problem) => new(null, problem);

    public IResult ToHttp() => Problem is { } problem ? problem.ToHttp()
        : Created ? Results.Created($"/api/count-rounds/{Round!.Header.Id}", Round)
        : Results.Ok(Round);
}

/// <summary>
/// The full count of a location (Tam sayım, T2-10, K7 to K11): a numbered record above the counts of its shelves, Gelenler and
/// Hasarlı. The counts know nothing of it and go on as ever: shelf by shelf, each locked and approved on its own, while selling
/// goes on. It writes no stock, neither for what was counted nor for what was not.
/// <para>
/// It takes no lock of the posting engine, only its own rows, so nothing that moves goods waits for it. A count begun at the very
/// moment it ends stays outside of it, which harms nothing.
/// </para>
/// </summary>
internal sealed partial class CountRoundService(
    InventoryDbContext db,
    IBranchDirectory branches,
    ICompanyDirectory company,
    IUserDirectory users,
    BinAccess access,
    ICurrentUser user,
    TimeProvider clock)
{
    /// <summary>Begins one; the same form sent again gets the one it began, as it stands.</summary>
    public async Task<CountRoundOutcome> StartAsync(StartCountRoundRequest request, CancellationToken cancellationToken)
    {
        if (PickListService.CheckKey(request.IdempotencyKey) is { } wrongKey)
        {
            return wrongKey;
        }

        if (!await access.CanOperateAsync(request.BranchId, cancellationToken))
        {
            return new OperationProblem(StatusCodes.Status403Forbidden, CountRoundRules.NoOperateMessage);
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note?.Length > CountRoundLimits.NoteLength)
        {
            return OperationProblem.Invalid("note", CountRoundRules.NoteLengthMessage);
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var round = new CountRound
        {
            Id = CountRoundRules.IdFor(companyId, request.IdempotencyKey!),
            CompanyId = companyId,
            BranchId = request.BranchId,
            Note = note,
            CreatedBy = user.UserId,
        };
        if (await ReplayAsync(round, cancellationToken) is { } replay)
        {
            return replay;
        }

        // The same form may win at any point below, and then its own is the open one: that is looked for before any refusal.
        var refused = await WriteAsync(ct => AddAsync(round, ct), cancellationToken);
        // Once written, a caller who hangs up stops nothing: the live signal of the answer goes out.
        return refused is null ? new CountRoundOutcome(await ReadDetailAsync(round, CancellationToken.None), null, Created: true)
            : await ReplayAsync(round, cancellationToken) is { } winner ? winner
            : refused;
    }

    /// <summary>
    /// Ends it (K11): refused while a count of the location is open, asked again when more places were not counted than the user was shown. Every place is written
    /// down with the code it has now and the count that counted it. An ended one is answered as it is.
    /// </summary>
    public async Task<CountRoundOutcome> CloseAsync(Guid id, int? confirmUncounted, CancellationToken cancellationToken)
    {
        var (round, problem) = await VisibleAsync(id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (!await access.CanOperateAsync(round!.BranchId, cancellationToken))
        {
            return new OperationProblem(StatusCodes.Status403Forbidden, CountRoundRules.NoOperateMessage);
        }

        var refused = await WriteAsync(ct => EndAsync(id, confirmUncounted, ct), cancellationToken);
        return refused is not null ? refused : await ReadAsync(id, CancellationToken.None);
    }

    private async Task<CountRoundOutcome?> ReplayAsync(CountRound sent, CancellationToken cancellationToken)
    {
        var made = await db.CountRounds.AsNoTracking().SingleOrDefaultAsync(r => r.Id == sent.Id, cancellationToken);
        return made is null ? null
            : made.BranchId == sent.BranchId ? new CountRoundOutcome(await ReadDetailAsync(made, cancellationToken), null)
            : new OperationProblem(StatusCodes.Status409Conflict, StockPosting.KeyReusedMessage, "idempotencyKey");
    }

    /// <summary>
    /// The open one of the location is looked for with the range held, so that a second start waits here, then sees the first; the
    /// number is drawn last, so a refusal uses up none.
    /// </summary>
    private async Task<OperationProblem?> AddAsync(CountRound round, CancellationToken cancellationToken)
    {
        var open = await db.CountRounds
            .FromSql($"SELECT * FROM inventory.CountRounds WITH (UPDLOCK, HOLDLOCK) WHERE BranchId = {round.BranchId} AND ClosedAt IS NULL")
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (open is not null)
        {
            return Conflict(CountRoundRules.OpenMessage(open.Code));
        }

        round.CreatedAt = clock.GetUtcNow();
        if (round.Code.Length == 0)
        {
            round.Code = await db.NextCountRoundCodeAsync(cancellationToken);
        }

        db.CountRounds.Add(round);
        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    private async Task<OperationProblem?> EndAsync(Guid id, int? confirmUncounted, CancellationToken cancellationToken)
    {
        var round = await db.CountRounds.FromSql($"SELECT * FROM inventory.CountRounds WITH (UPDLOCK, ROWLOCK) WHERE Id = {id}")
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (round is not { ClosedAt: null })
        {
            return null;
        }

        var places = (await OpenPlacesAsync([id], cancellationToken))[id].ToList();
        if (places.Count(p => CountRoundTexts.HasOpenCount(p.State)) is > 0 and var open)
        {
            return Conflict(CountRoundTexts.OpenCounts(open));
        }

        // Confirmed is the number the user was shown: a shelf opened since then was never asked about.
        if (places.Count(p => p.State == CountRoundPlaceState.NotCounted) is var uncounted && uncounted > (confirmUncounted ?? 0))
        {
            return OperationProblem.Invalid("confirmUncounted", CountRoundTexts.Uncounted(uncounted));
        }

        db.CountRoundShelves.AddRange(places.Select(p => new CountRoundShelf { RoundId = id, BinId = p.BinId, BinCode = p.BinCode, CountId = p.Count?.Id }));
        await db.SaveChangesAsync(cancellationToken);
        var at = clock.GetUtcNow();
        await db.CountRounds.Where(r => r.Id == id).ExecuteUpdateAsync(
            set => set.SetProperty(r => r.ClosedAt, at).SetProperty(r => r.ClosedBy, user.UserId), cancellationToken);
        return null;
    }

    /// <summary>One transaction; a deadlock or another full count begun meanwhile starts it over, with the posting engine's limit.</summary>
    private async Task<OperationProblem?> WriteAsync(Func<CancellationToken, Task<OperationProblem?>> write, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= StockPosting.MaxAttempts; attempt++)
        {
            db.ChangeTracker.Clear();
            await using (var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken))
            {
                try
                {
                    var refused = await write(cancellationToken);
                    if (refused is null)
                    {
                        await transaction.CommitAsync(cancellationToken);
                    }

                    db.ChangeTracker.Clear();
                    return refused;
                }
                catch (DbUpdateException exception) when (ApiProblems.IsUniqueViolation(exception, CountRoundModel.PrimaryKey))
                {
                    // The same form, sent twice at once: the other one won.
                    db.ChangeTracker.Clear();
                    return Conflict(StockPosting.BusyMessage);
                }
                catch (Exception exception) when (StockPosting.IsDeadlock(exception)
                    || (exception is DbUpdateException met && ApiProblems.IsUniqueViolation(met, CountRoundModel.OpenBranchIndex)))
                {
                    // The range held keeps the index of open ones from being met; it is there for whoever writes the table without it.
                    // Started over, the form sees the other one and names it.
                }
            }

            db.ChangeTracker.Clear();
            await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(5, 25) * attempt), cancellationToken);
        }

        return Conflict(StockPosting.BusyMessage);
    }

    private static OperationProblem Conflict(string message) => new(StatusCodes.Status409Conflict, message);
}
