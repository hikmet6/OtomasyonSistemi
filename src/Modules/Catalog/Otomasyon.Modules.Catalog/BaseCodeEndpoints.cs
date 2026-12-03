using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Belts;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Catalog;

internal static class BaseCodeRules
{
    public const int CodeLength = 60;
    public const int TextValueLength = 100;
    public const int ListCount = 500;

    /// <summary>The largest absolute number value that fits the column (precision 18, scale 4).</summary>
    public const decimal MaxNumber = 99_999_999_999_999m;
}

/// <summary>Base codes (Ana Kod): the brand-independent code of a category with its attribute values.</summary>
internal static class BaseCodeEndpoints
{
    private static readonly ApiProblems.UniqueIndex DuplicateCode =
        new("IX_BaseCodes_CompanyId_CategoryId_CanonicalCode", "code", "Bu kategoride bu ana kod zaten var.");

    private const string ProfileForeignKey = "FK_BeltSpecs_BeltProfiles_ProfileId";

    private const string ProfileGoneMessage = "Kayış profili siz kaydederken başka biri tarafından silindi; profili yeniden seçip kaydedin.";

    public static void Map(IEndpointRouteBuilder api)
    {
        var baseCodes = api.MapGroup("/base-codes");
        var view = PermissionPolicy.For(CatalogPermissions.ProductsView);
        baseCodes.MapGet("/", SearchAsync).RequireAuthorization(view);
        baseCodes.MapGet("/{id:guid}", GetAsync).RequireAuthorization(view);

        var manage = baseCodes.MapGroup("").RequireAuthorization(PermissionPolicy.For(CatalogPermissions.ProductsManage));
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
            return ApiProblems.Validation("attributeId", "Değer aralığı için özellik seçin.");
        }

        var found = await query.OrderBy(b => b.Code).Take(BaseCodeRules.ListCount).ToListAsync(cancellationToken);
        return Results.Ok(found.Select(ToSummary).ToList());
    }

    private static async Task<IResult> GetAsync(Guid id, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var baseCode = await WithChildren(db.BaseCodes.AsNoTracking()).SingleOrDefaultAsync(b => b.Id == id, cancellationToken);
        return baseCode is null ? Results.NotFound() : Results.Ok(ToSummary(baseCode));
    }

    private static async Task<IResult> CreateAsync(
        SaveBaseCodeRequest request, CatalogDbContext db, BaseCodeCanonicalizer canonicalizer, ICompanyDirectory company, CancellationToken cancellationToken)
    {
        var baseCode = new BaseCode { Id = Guid.CreateVersion7() };
        if (await ApplyAsync(request, baseCode, db, canonicalizer, cancellationToken) is { } problem)
        {
            return problem;
        }

        baseCode.CompanyId = await company.GetCompanyIdAsync(cancellationToken);
        db.BaseCodes.Add(baseCode);
        try
        {
            return await ApiProblems.SaveUniqueAsync(db, cancellationToken, DuplicateCode)
                ?? Results.Created($"/api/base-codes/{baseCode.Id}", await SummaryAsync(baseCode, db, cancellationToken));
        }
        catch (DbUpdateException exception) when (ApiProblems.IsForeignKeyViolation(exception, ProfileForeignKey))
        {
            return ApiProblems.Conflict(ProfileGoneMessage);
        }
    }

    private static async Task<IResult> UpdateAsync(
        Guid id, SaveBaseCodeRequest request, CatalogDbContext db, BaseCodeCanonicalizer canonicalizer, CancellationToken cancellationToken)
    {
        var baseCode = await db.BaseCodes.Include(b => b.Values).Include(b => b.Belt).SingleOrDefaultAsync(b => b.Id == id, cancellationToken);
        if (baseCode is null)
        {
            return Results.NotFound();
        }

        if (request.CategoryId != baseCode.CategoryId && await db.Products.AnyAsync(p => p.BaseCodeId == id, cancellationToken))
        {
            return ApiProblems.Validation("categoryId", "Stok kartı olan bir ana kodun kategorisi değiştirilemez.");
        }

        if (await ApplyAsync(request, baseCode, db, canonicalizer, cancellationToken) is { } problem)
        {
            return problem;
        }

        try
        {
            return await ApiProblems.SaveUniqueAsync(db, cancellationToken, DuplicateCode)
                ?? Results.Ok(await SummaryAsync(baseCode, db, cancellationToken));
        }
        catch (DbUpdateException exception) when (ApiProblems.IsForeignKeyViolation(exception, ProfileForeignKey))
        {
            return ApiProblems.Conflict(ProfileGoneMessage);
        }
    }

    private static async Task<IResult?> ApplyAsync(
        SaveBaseCodeRequest request, BaseCode baseCode, CatalogDbContext db, BaseCodeCanonicalizer canonicalizer, CancellationToken cancellationToken)
    {
        var code = DefinitionRules.Text(request.Code, BaseCodeRules.CodeLength);
        if (code is null)
        {
            return ApiProblems.Validation("code", $"Ana kod gerekli ve en fazla {BaseCodeRules.CodeLength} karakter olabilir.");
        }

        var category = await db.Categories.AsNoTracking().Include(c => c.Attributes).SingleOrDefaultAsync(c => c.Id == request.CategoryId, cancellationToken);
        if (category is null)
        {
            return ApiProblems.Validation("categoryId", "Kategori bulunamadı.");
        }

        var resolved = await canonicalizer.ResolveAsync(category.CodeScheme, code, baseCode.Belt?.ProfileId, cancellationToken);
        if (resolved.CanonicalCode is not { } canonical)
        {
            return ApiProblems.Validation("code", resolved.Problem!);
        }

        if (resolved.Belt is not null && request.Values is { Count: > 0 })
        {
            return ApiProblems.Validation("values", "Kayış kategorisinde ana kod özellik değeri almaz; ölçüler koddan okunur.");
        }

        var values = new List<BaseCodeValue>();
        foreach (var value in request.Values ?? [])
        {
            var attribute = category.Attributes.SingleOrDefault(a => a.Id == value.AttributeId);
            if (attribute is null)
            {
                return ApiProblems.Validation("values", "Özellik bu kategorinin şablonunda yok.");
            }

            if (values.Any(v => v.AttributeId == attribute.Id))
            {
                return ApiProblems.Validation("values", $"\"{attribute.Name}\" özelliği birden çok kez girilmiş.");
            }

            if (attribute.ValueType == AttributeValueType.Number)
            {
                if (value.NumberValue is not { } number || Math.Abs(number) > BaseCodeRules.MaxNumber)
                {
                    return ApiProblems.Validation("values", $"\"{attribute.Name}\" için bir sayı girin.");
                }

                values.Add(new BaseCodeValue { BaseCodeId = baseCode.Id, AttributeId = attribute.Id, NumberValue = number });
            }
            else
            {
                var text = DefinitionRules.Text(value.TextValue, BaseCodeRules.TextValueLength);
                if (text is null)
                {
                    return ApiProblems.Validation(
                        "values", $"\"{attribute.Name}\" için en fazla {BaseCodeRules.TextValueLength} karakterlik bir metin girin.");
                }

                values.Add(new BaseCodeValue { BaseCodeId = baseCode.Id, AttributeId = attribute.Id, TextValue = text });
            }
        }

        baseCode.Code = code;
        baseCode.CanonicalCode = canonical;
        baseCode.CategoryId = category.Id;

        // Values are matched by attribute (the key) so an unchanged one is not deleted and inserted again.
        foreach (var old in baseCode.Values.Where(o => values.All(v => v.AttributeId != o.AttributeId)).ToList())
        {
            baseCode.Values.Remove(old);
            db.BaseCodeValues.Remove(old);
        }

        foreach (var value in values)
        {
            var existing = baseCode.Values.SingleOrDefault(v => v.AttributeId == value.AttributeId);
            if (existing is null)
            {
                baseCode.Values.Add(value);
            }
            else
            {
                existing.NumberValue = value.NumberValue;
                existing.TextValue = value.TextValue;
            }
        }

        SetBelt(baseCode, resolved.Belt, db);
        return null;
    }

    /// <summary>Writes, changes or removes the belt dimensions so they follow the code just read.</summary>
    private static void SetBelt(BaseCode baseCode, ParsedBeltCode? belt, CatalogDbContext db)
    {
        if (belt is null)
        {
            if (baseCode.Belt is { } old)
            {
                db.BeltSpecs.Remove(old);
                baseCode.Belt = null;
            }

            return;
        }

        baseCode.Belt ??= new BeltSpec { BaseCodeId = baseCode.Id };
        baseCode.Belt.ProfileId = belt.Profile.Id;
        baseCode.Belt.ReferenceLengthMm = belt.ReferenceLengthMm;
        baseCode.Belt.RibCount = belt.RibCount;
        baseCode.Belt.WidthMm = belt.WidthMm;
    }

    /// <summary>The summary of a base code just saved; its profile is read for the belt dimensions.</summary>
    private static async Task<BaseCodeSummary> SummaryAsync(BaseCode baseCode, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var profile = baseCode.Belt is { } belt
            ? await db.BeltProfiles.AsNoTracking().SingleAsync(p => p.Id == belt.ProfileId, cancellationToken)
            : null;
        return ToSummary(baseCode, profile);
    }

    private static IQueryable<BaseCode> WithChildren(IQueryable<BaseCode> baseCodes) =>
        baseCodes.Include(b => b.Values).Include(b => b.Belt).ThenInclude(s => s!.Profile);

    internal static BaseCodeSummary ToSummary(BaseCode b) => ToSummary(b, b.Belt?.Profile);

    private static BaseCodeSummary ToSummary(BaseCode b, BeltProfile? profile) =>
        new(b.Id, b.Code, b.CanonicalCode, b.CategoryId, [.. b.Values.Select(v => new AttributeValue(v.AttributeId, v.NumberValue, v.TextValue))],
            b.Belt is { } belt && profile is not null ? BeltSummary(belt, BeltProfileSource.Info(profile)) : null);

    private static BeltSpecSummary BeltSummary(BeltSpec belt, BeltProfileInfo profile)
    {
        var lengths = BeltLength.AllTypes(belt.ReferenceLengthMm, profile);
        return new BeltSpecSummary(
            profile.Id, profile.Code, profile.Kind, belt.ReferenceLengthMm, profile.DefaultLengthType,
            lengths.LiMm, lengths.LwMm, lengths.LaMm, belt.RibCount, belt.WidthMm);
    }
}
