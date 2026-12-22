using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>
/// The one way stock changes (ADR 0003, 0007). A posting is checked (shape, cards, units, places, access), then written
/// in one transaction: the bins it touches are share-locked and re-read, the sources are resolved to balances, batches
/// are found or opened, every balance is changed with a single conditional statement in key order (an exit only when
/// there is enough, so no balance goes below zero), and the movement with its lines is added. A deadlock or a source
/// that ran dry meanwhile starts the attempt over (see <see cref="WriteAsync"/> for the limits).
/// </summary>
internal sealed partial class StockPosting(
    InventoryDbContext db,
    StockPicker picker,
    IProductCatalog catalog,
    IPartyDirectory parties,
    IBranchAccess access,
    IBranchDirectory branches,
    ICompanyDirectory company,
    TimeProvider clock,
    IEnumerable<IStockPostedHandler> handlers,
    IEnumerable<IPostingProbe> probes,
    IOptionsMonitor<CountLockOptions> countLock,
    ILogger<StockPosting> logger) : IStockPosting
{
    /// <summary>Attempts in all when the posting keeps losing deadlocks.</summary>
    public const int MaxAttempts = 4;

    /// <summary>Attempts in all when the stock keeps moving between reading and writing (each one is another posting's commit).</summary>
    public const int MaxMovedAttempts = 32;

    public const string BusyMessage = "Stok şu an değişiyor, tekrar deneyin.";

    public const string KeyReusedMessage = "Bu işlem anahtarı başka bir işlem için kullanıldı.";

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    private static readonly TimeZoneInfo Istanbul = FindIstanbul();

    public async Task<PostingOutcome> PostAsync(PostingRequest request, PostingActor actor, CancellationToken cancellationToken = default)
    {
        if (MovementRules.CheckShape(request) is { } shape)
        {
            return shape;
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var hash = RequestHash.Compute(request);
        if (request.IdempotencyKey is { } key && await ReplayAsync(companyId, key, hash, request, actor, cancellationToken) is { } replay)
        {
            return replay;
        }

        // Not part of the body's hash, and asked only of a form that writes: a replay has its answer already.
        if (request.OverrideAllocation && !actor.MayOverrideAllocation)
        {
            return new PostingFailure(PostingFailureCode.Forbidden, OverrideMessage);
        }

        var context = await ReadContextAsync(request, actor, cancellationToken);
        if (context.Failure is { } failure)
        {
            return failure;
        }

        var movement = new MovementHeader(
            request.Kind, request.Reason?.Trim(), request.Note?.Trim(), request.PartyId, request.Document, request.IdempotencyKey, hash, null, request.NewDocument,
            request.OverrideAllocation);
        var moves = request.Lines.Select(l => l.ProductId).Distinct().ToList();
        var outcome = await WriteAsync(
            companyId, actor, movement, context.Context!, ct => PlanPostingAsync(request, context.Context!, ct),
            (MovementRules.MayLowerAvailable(request.Kind) ? moves : [], moves), cancellationToken);

        // A concurrent send of the same key may have won meanwhile: this one then waited on its rows and found the stock
        // gone, or found the key taken. The winner's commit came first, so its result is there to answer with.
        if (outcome.Failure is not null && request.IdempotencyKey is { } sent
            && await ReplayAsync(companyId, sent, hash, request, actor, cancellationToken) is { } winner)
        {
            return winner;
        }

        return outcome;
    }

    /// <summary>
    /// The first result of an idempotency key: the same body gets it back (to a user who may post at its location), another
    /// body is a conflict. Every line is mapped back to its request line as the first answer did: the ledger lines follow
    /// the request lines in order, and a picked line's parts add up to its quantity in base units.
    /// </summary>
    private async Task<PostingOutcome?> ReplayAsync(
        Guid companyId, string key, byte[] hash, PostingRequest request, PostingActor actor, CancellationToken cancellationToken)
    {
        var existing = await db.StockMovements.AsNoTracking()
            .Where(m => m.CompanyId == companyId && m.IdempotencyKey == key)
            .Select(m => new { m.Id, m.RequestHash })
            .SingleOrDefaultAsync(cancellationToken);
        if (existing is null)
        {
            return null;
        }

        if (existing.RequestHash is null || !existing.RequestHash.AsSpan().SequenceEqual(hash))
        {
            return new PostingFailure(PostingFailureCode.Conflict, KeyReusedMessage, Field: "idempotencyKey");
        }

        var lines = await db.StockMovementLines.AsNoTracking().Where(l => l.MovementId == existing.Id).OrderBy(l => l.LineNo).ToListAsync(cancellationToken);
        var binIds = lines.SelectMany(l => new[] { l.FromBinId, l.ToBinId }).OfType<Guid>().Distinct().ToList();
        var branchId = await db.Bins.AsNoTracking().Where(b => binIds.Contains(b.Id)).Select(b => b.BranchId).FirstAsync(cancellationToken);
        var level = (await access.ListAsync(actor.UserId, cancellationToken)).FirstOrDefault(e => e.BranchId == branchId)?.Level;
        if (level != BranchAccessLevel.Operate)
        {
            return new PostingFailure(PostingFailureCode.Forbidden, NoAccessMessage);
        }

        var indexes = await RequestIndexesAsync(request, lines, cancellationToken);
        return new PostedMovement(existing.Id, AlreadyPosted: true, [.. lines.Select((l, i) => ToPosted(l, indexes[i]))]);
    }

    /// <summary>The request line of every ledger line; -1 throughout when they do not line up (they always should).</summary>
    private async Task<int[]> RequestIndexesAsync(PostingRequest request, IReadOnlyList<StockMovementLine> lines, CancellationToken cancellationToken)
    {
        // One catalog question per card and unit (an import chunk repeats them), none for the base unit.
        var products = request.Lines.Any(l => l.UnitId is not null)
            ? await catalog.FindManyAsync([.. request.Lines.Where(l => l.UnitId is not null).Select(l => l.ProductId).Distinct()], cancellationToken)
            : new Dictionary<Guid, ProductInfo>();
        var factors = new Dictionary<(Guid, Guid), decimal>();
        var wanted = new decimal[request.Lines.Count];
        for (var i = 0; i < wanted.Length; i++)
        {
            var line = request.Lines[i];
            var factor = 1m;
            if (line.UnitId is { } unitId && !(products.TryGetValue(line.ProductId, out var product) && product.BaseUnitId == unitId))
            {
                if (!factors.TryGetValue((line.ProductId, unitId), out factor))
                {
                    factor = await catalog.GetUnitFactorAsync(line.ProductId, unitId, cancellationToken) ?? 1m;
                    factors[(line.ProductId, unitId)] = factor;
                }
            }

            wanted[i] = line.Quantity * factor;
        }

        var indexes = new int[lines.Count];
        var current = 0;
        var left = wanted.Length > 0 ? wanted[0] : 0m;
        for (var i = 0; i < lines.Count; i++)
        {
            while (left <= 0 && current < wanted.Length - 1)
            {
                left = wanted[++current];
            }

            if (wanted.Length == 0 || lines[i].ProductId != request.Lines[current].ProductId)
            {
                return [.. Enumerable.Repeat(-1, lines.Count)];
            }

            indexes[i] = current;
            left -= lines[i].Quantity;
        }

        return indexes;
    }

    /// <summary>Today in Istanbul: the server runs in UTC, and goods received between midnight and 03:00 belong to the new day.</summary>
    private DateOnly Today() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Istanbul).DateTime);

    private static TimeZoneInfo FindIstanbul()
    {
        foreach (var id in new[] { "Europe/Istanbul", "Turkey Standard Time" })
        {
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone))
            {
                return zone;
            }
        }

        return TimeZoneInfo.CreateCustomTimeZone("Europe/Istanbul", TimeSpan.FromHours(3), "Istanbul", "Istanbul");
    }

    private static string Amount(decimal quantity) => quantity.ToString("0.###", Turkish);

    private static PostedLine ToPosted(StockMovementLine line, int requestIndex) =>
        new(line.LineNo, requestIndex, line.ProductId, line.Quantity, line.FromBinId, line.ToBinId, line.BatchId, line.FromConditionId, line.ToConditionId);

    internal static bool IsDeadlock(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException { Number: 1205 })
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsDuplicateKey(SqlException exception) => exception.Number is 2601 or 2627;
}
