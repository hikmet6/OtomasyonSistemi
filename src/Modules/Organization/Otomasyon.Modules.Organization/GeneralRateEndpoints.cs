using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Organization.Persistence;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Organization;

internal sealed class GeneralRateDirectory(OrganizationDbContext db, ICompanyDirectory company) : IGeneralRateDirectory
{
    public async Task<IReadOnlyList<GeneralRateInfo>> GetNewestAsync(CancellationToken cancellationToken = default) =>
        [.. (await NewestAsync(db, await company.GetCompanyIdAsync(cancellationToken), cancellationToken)).Select(r => new GeneralRateInfo(r.Currency, r.Rate, r.EnteredAt))];

    /// <summary>The last entry of each currency by the order of writing: two of the same moment have one winner too.</summary>
    internal static async Task<List<GeneralRate>> NewestAsync(OrganizationDbContext db, Guid companyId, CancellationToken cancellationToken)
    {
        var newest = new List<GeneralRate>();
        foreach (var currency in GeneralRateCurrencies.All)
        {
            if (await db.GeneralRates.AsNoTracking().Where(r => r.CompanyId == companyId && r.Currency == currency).OrderByDescending(r => r.Id).FirstOrDefaultAsync(cancellationToken) is { } rate)
            {
                newest.Add(rate);
            }
        }

        return newest;
    }
}

/// <summary>Genel Kur (ADR 0032): the newest rates for whoever is signed in; entering one and the history for whoever manages them.</summary>
internal static class GeneralRateEndpoints
{
    private const int DefaultTake = 20;
    private const int MaxTake = 200;

    public static void Map(IEndpointRouteBuilder api)
    {
        var rates = api.MapGroup("/general-rates");
        rates.MapGet("/", async (IGeneralRateDirectory directory, CancellationToken cancellationToken) =>
            Results.Ok(await directory.GetNewestAsync(cancellationToken))).RequireAuthorization();

        var manage = rates.MapGroup("").RequireAuthorization(PermissionPolicy.For(OrganizationPermissions.RatesManage));
        manage.MapPost("/", EnterAsync);
        manage.MapGet("/history", HistoryAsync);
    }

    private static async Task<IResult> EnterAsync(
        EnterGeneralRateRequest request,
        OrganizationDbContext db,
        ICompanyDirectory company,
        ICurrentUser user,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var currency = GeneralRateRules.Normalize(request.Currency);
        if (GeneralRateRules.Check(request.IdempotencyKey, currency, request.Rate) is { } wrong)
        {
            return ApiProblems.Validation(wrong.Field, wrong.Message);
        }

        var (key, rate) = (request.IdempotencyKey!, request.Rate!.Value);
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        if (await WrittenAsync() is { } before)
        {
            return Answer(before);
        }

        var entry = new GeneralRate
        {
            CompanyId = companyId, Currency = currency, Rate = rate, EnteredAt = clock.GetUtcNow(), EnteredBy = user.UserId, IdempotencyKey = key,
        };
        db.GeneralRates.Add(entry);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception, OrganizationDbContext.RateKeyIndex))
        {
            // The same form was sent twice and the other one got in first.
            db.ChangeTracker.Clear();
            return Answer((await WrittenAsync())!);
        }

        return Answer(entry);

        Task<GeneralRate?> WrittenAsync() =>
            db.GeneralRates.AsNoTracking().SingleOrDefaultAsync(r => r.CompanyId == companyId && r.IdempotencyKey == key, cancellationToken);

        IResult Answer(GeneralRate written) => written.Currency == currency && written.Rate == rate
            ? Results.Ok(new GeneralRateInfo(written.Currency, written.Rate, written.EnteredAt))
            : ApiProblems.Conflict("Bu işlem anahtarı başka bir işlem için kullanıldı.");
    }

    private static async Task<IResult> HistoryAsync(
        int? skip, int? take, OrganizationDbContext db, ICompanyDirectory company, IUserDirectory users, CancellationToken cancellationToken)
    {
        if (skip < 0)
        {
            return ApiProblems.Validation("skip", "Atlanacak satır sayısı eksi olamaz.");
        }

        if (take is < 1 or > MaxTake)
        {
            return ApiProblems.Validation("take", $"Bir sayfada 1 ile {MaxTake} arası satır istenebilir.");
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var newest = await GeneralRateDirectory.NewestAsync(db, companyId, cancellationToken);
        var entries = db.GeneralRates.AsNoTracking().Where(r => r.CompanyId == companyId);
        var total = await entries.CountAsync(cancellationToken);
        var rows = await entries.OrderByDescending(r => r.Id).Skip(skip ?? 0).Take(take ?? DefaultTake).ToListAsync(cancellationToken);
        var names = await users.FindManyAsync([.. newest.Concat(rows).Select(r => r.EnteredBy).OfType<Guid>().Distinct()], cancellationToken);
        return Results.Ok(new GeneralRateHistory([.. newest.Select(Entry)], total, [.. rows.Select(Entry)]));

        GeneralRateEntry Entry(GeneralRate rate) => new(
            rate.Currency, rate.Rate, rate.EnteredAt, rate.EnteredBy is { } id && names.TryGetValue(id, out var user) ? user.FullName : null);
    }
}
