using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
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
/// that ran dry meanwhile starts the attempt over, at most three more times.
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
    ILogger<StockPosting> logger) : IStockPosting
{
    public const int MaxAttempts = 4;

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
        if (request.IdempotencyKey is { } key && await ReplayAsync(companyId, key, hash, cancellationToken) is { } replay)
        {
            return replay;
        }

        var context = await ReadContextAsync(request, actor, cancellationToken);
        if (context.Failure is { } failure)
        {
            return failure;
        }

        var movement = new MovementHeader(
            request.Kind, request.Reason?.Trim(), request.Note?.Trim(), request.PartyId, request.Document, request.IdempotencyKey, hash, null);
        return await WriteAsync(companyId, actor, movement, context.Context!, ct => PlanPostingAsync(request, context.Context!, ct), cancellationToken);
    }

    /// <summary>The first result of an idempotency key: the same body gets it back, another body is a conflict.</summary>
    private async Task<PostingOutcome?> ReplayAsync(Guid companyId, string key, byte[] hash, CancellationToken cancellationToken)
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
        return new PostedMovement(existing.Id, AlreadyPosted: true, [.. lines.Select(l => ToPosted(l, requestIndex: -1))]);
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

    private static bool IsDeadlock(Exception exception)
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
