using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Belts;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Catalog.Search;
using Otomasyon.Modules.Catalog.Writing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog;

/// <summary>Base codes (Ana Kod): the brand-independent code of a category with its attribute values; the rules live in <see cref="BaseCodeWriter"/>.</summary>
internal static class BaseCodeEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var baseCodes = api.MapGroup("/base-codes");
        var view = PermissionPolicy.For(CatalogPermissions.ProductsView);
        baseCodes.MapGet("/", SearchAsync).RequireAuthorization(view);
        baseCodes.MapGet("/{id:guid}", GetAsync).RequireAuthorization(view);

        var manage = baseCodes.MapGroup("").RequireAuthorization(PermissionPolicy.For(CatalogPermissions.ProductsManage)).PublishesBaseCode();
        manage.MapPost("/", CreateAsync);
        manage.MapPut("/{id:guid}", UpdateAsync);
    }

    /// <summary>
    /// Lists base codes by code text (<c>q</c>, matched on the normalized code), category, and the range of one
    /// number attribute (<c>attributeId</c> with <c>min</c> and/or <c>max</c>), for example every 6200 series
    /// bearing with an inner diameter from 15 to 25. A belt code in <c>q</c> also finds the belt base code it reads
    /// into (<c>SPC 5244 Li</c> finds <c>SPC5300LW</c>); a size query (<c>17x1350</c>) finds only the belts of that size.
    /// </summary>
    private static async Task<IResult> SearchAsync(
        string? q, Guid? categoryId, Guid? attributeId, decimal? min, decimal? max, CatalogDbContext db, BeltSearch beltSearch,
        CancellationToken cancellationToken)
    {
        var (query, problem) = await QueryAsync(q, categoryId, attributeId, min, max, db, beltSearch, cancellationToken);
        if (query is null)
        {
            return ApiProblems.Validation(problem!.Value.Field, problem.Value.Message);
        }

        var found = await query.Take(BaseCodeRules.ListCount).ToListAsync(cancellationToken);
        return Results.Ok(found.Select(ToSummary).ToList());
    }

    /// <summary>The base code list's query, ordered (the screen takes the first page; the Excel export pages through it).</summary>
    internal static async Task<(IQueryable<BaseCode>? Query, (string Field, string Message)? Problem)> QueryAsync(
        string? q, Guid? categoryId, Guid? attributeId, decimal? min, decimal? max, CatalogDbContext db, BeltSearch beltSearch,
        CancellationToken cancellationToken)
    {
        IQueryable<BaseCode> query = WithChildren(db.BaseCodes.AsNoTracking());
        if (categoryId is { } category)
        {
            query = query.Where(b => b.CategoryId == category);
        }

        var belt = await beltSearch.FindAsync(q, cancellationToken);
        var normalized = CodeNormalizer.Normalize(q);
        if (belt is { IsSizeQuery: true })
        {
            var sizeIds = belt.BaseCodeIds;
            query = query.Where(b => sizeIds.Contains(b.Id));
        }
        else if (belt is not null)
        {
            var beltIds = belt.BaseCodeIds;
            query = query.Where(b => (normalized.Length > 0 && b.CanonicalCode.Contains(normalized)) || beltIds.Contains(b.Id));
        }
        else if (normalized.Length > 0)
        {
            // A size no V profile has (100*300) is text, found in every spelling of its separator.
            var size = CodeNormalizer.Normalize(BeltSearch.SizeText(q));
            var hasSize = size.Length > 0;
            query = query.Where(b => b.CanonicalCode.Contains(normalized)
                || (hasSize && b.CanonicalCode.Replace("*", "X").Replace("×", "X").Contains(size)));
        }

        if (attributeId is { } attribute && (min is not null || max is not null))
        {
            query = query.Where(b => b.Values.Any(v =>
                v.AttributeId == attribute
                && (min == null || v.NumberValue >= min)
                && (max == null || v.NumberValue <= max)));
        }
        else if (min is not null || max is not null)
        {
            return (null, ("attributeId", "Değer aralığı için özellik seçin."));
        }

        // A code is unique in its category only; the id keeps equal codes in one order from page to page.
        return (query.OrderBy(b => b.Code).ThenBy(b => b.Id), null);
    }

    private static async Task<IResult> GetAsync(Guid id, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var baseCode = await WithChildren(db.BaseCodes.AsNoTracking()).SingleOrDefaultAsync(b => b.Id == id, cancellationToken);
        return baseCode is null ? Results.NotFound() : Results.Ok(ToSummary(baseCode));
    }

    private static async Task<IResult> CreateAsync(SaveBaseCodeRequest request, BaseCodeWriter writer, CatalogDbContext db, CancellationToken cancellationToken) =>
        await (await writer.CreateAsync(request, cancellationToken)).ToHttpAsync(
            async baseCode => Results.Created($"/api/base-codes/{baseCode.Id}", await SummaryAsync(baseCode, db, cancellationToken)));

    private static async Task<IResult> UpdateAsync(
        Guid id, SaveBaseCodeRequest request, BaseCodeWriter writer, CatalogDbContext db, CancellationToken cancellationToken) =>
        await (await writer.UpdateAsync(id, request, cancellationToken)).ToHttpAsync(
            async baseCode => Results.Ok(await SummaryAsync(baseCode, db, cancellationToken)));

    /// <summary>The summary of a base code just saved; its profile is read for the belt dimensions.</summary>
    private static async Task<BaseCodeSummary> SummaryAsync(BaseCode baseCode, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var profile = baseCode.Belt is { } belt
            ? await db.BeltProfiles.AsNoTracking().SingleAsync(p => p.Id == belt.ProfileId, cancellationToken)
            : null;
        return ToSummary(baseCode, profile);
    }

    internal static IQueryable<BaseCode> WithChildren(IQueryable<BaseCode> baseCodes) =>
        baseCodes.Include(b => b.Values).Include(b => b.Belt).ThenInclude(s => s!.Profile);

    internal static BaseCodeSummary ToSummary(BaseCode b) => ToSummary(b, b.Belt?.Profile);

    private static BaseCodeSummary ToSummary(BaseCode b, BeltProfile? profile) =>
        new(b.Id, b.Code, b.CanonicalCode, b.CategoryId, [.. b.Values.Select(v => new AttributeValue(v.AttributeId, v.NumberValue, v.TextValue))],
            b.Belt is { } belt && profile is not null ? BeltSummary(belt, BeltProfileSource.Info(profile)) : null, b.RowVersion);

    private static BeltSpecSummary BeltSummary(BeltSpec belt, BeltProfileInfo profile)
    {
        var lengths = BeltLength.AllTypes(belt.ReferenceLengthMm, profile);
        return new BeltSpecSummary(
            profile.Id, profile.Code, profile.Kind, belt.ReferenceLengthMm, profile.DefaultLengthType,
            lengths.LiMm, lengths.LwMm, lengths.LaMm, belt.RibCount, belt.WidthMm);
    }
}
