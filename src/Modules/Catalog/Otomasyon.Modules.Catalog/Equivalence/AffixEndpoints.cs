using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>
/// The affix dictionary (Ek Kod Sözlüğü). Every change raises the equivalence version for the cards it can reach (the
/// entry's category subtree, its brand or every brand), and the background recompute re-keys them.
/// </summary>
internal static class AffixEndpoints
{
    private const string StaleMessage = "Sözlük kaydı siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";

    private static readonly ApiProblems.UniqueIndex[] Duplicates =
    [
        new("IX_AffixDefinitions_CompanyId_CategoryId_Position_Token_BrandId", "token", "Bu kategoride bu konumda bu marka için bu jeton zaten var."),
        new("IX_AffixDefinitions_CompanyId_CategoryId_Position_Token_NoBrand", "token", "Bu kategoride bu konumda markasız bu jeton zaten var."),
    ];

    public static void Map(IEndpointRouteBuilder api)
    {
        var affixes = api.MapGroup("/affixes");
        affixes.MapGet("/", ListAsync).RequireAuthorization(PermissionPolicy.For(CatalogPermissions.EquivalenceView));

        var manage = affixes.MapGroup("").RequireAuthorization(PermissionPolicy.For(CatalogPermissions.EquivalenceManage));
        manage.MapPost("/", CreateAsync);
        manage.MapPut("/{id:guid}", UpdateAsync);
        manage.MapDelete("/{id:guid}", DeleteAsync);
    }

    /// <summary>
    /// Lists the dictionary by token. <c>categoryId</c> keeps the entries that count for that category (its own, its
    /// ancestors') and those of its subcategories; <c>q</c> matches the token or the description.
    /// </summary>
    private static async Task<IResult> ListAsync(
        string? q, Guid? categoryId, AffixPosition? position, Guid? brandId, bool? isActive, string? classCode, CatalogDbContext db, CancellationToken cancellationToken) =>
        Results.Ok(await ListRowsAsync(q, categoryId, position, brandId, isActive, classCode, db, EquivalenceRules.ListCount, cancellationToken));

    /// <summary>The dictionary list's query; the screen takes <see cref="EquivalenceRules.ListCount"/>, the Excel export all.</summary>
    internal static async Task<List<AffixDefinitionSummary>> ListRowsAsync(
        string? q, Guid? categoryId, AffixPosition? position, Guid? brandId, bool? isActive, string? classCode, CatalogDbContext db, int limit,
        CancellationToken cancellationToken)
    {
        var rows = db.AffixDefinitions.AsNoTracking();
        if (categoryId is { } category)
        {
            var tree = await db.Categories.AsNoTracking().Select(c => new { c.Id, c.ParentId }).ToListAsync(cancellationToken);
            var related = new HashSet<Guid>();
            for (Guid? at = category; at is { } id && related.Add(id); at = tree.FirstOrDefault(c => c.Id == id)?.ParentId)
            {
            }

            var below = new List<Guid> { category };
            for (var i = 0; i < below.Count; i++)
            {
                below.AddRange(tree.Where(c => c.ParentId == below[i] && !below.Contains(c.Id)).Select(c => c.Id));
            }

            related.UnionWith(below);
            rows = rows.Where(a => related.Contains(a.CategoryId));
        }

        if (position is { } p)
        {
            rows = rows.Where(a => a.Position == p);
        }

        if (brandId is { } brand)
        {
            rows = rows.Where(a => a.BrandId == brand);
        }

        if (isActive is { } active)
        {
            rows = rows.Where(a => a.IsActive == active);
        }

        if (!string.IsNullOrWhiteSpace(classCode))
        {
            var code = AffixRules.NormalizeClass(classCode);
            rows = rows.Where(a => ("," + a.ClassCodes + ",").Contains("," + code + ","));
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var token = CodeNormalizer.Normalize(q);
            var text = q.Trim();
            rows = rows.Where(a => a.Token.Contains(token) || (a.Description != null && a.Description.Contains(text)));
        }

        var list = await rows.OrderBy(a => a.Token).ThenBy(a => a.Position).Take(limit).ToListAsync(cancellationToken);
        return await AffixWriter.SummariesAsync(list, db, cancellationToken);
    }

    private static async Task<IResult> CreateAsync(
        SaveAffixDefinitionRequest request, CatalogDbContext db, EquivalenceVersions versions, ICompanyDirectory company, CancellationToken cancellationToken)
    {
        var affix = new AffixDefinition { Id = Guid.CreateVersion7(), Source = AffixSource.Manual };
        if (await ApplyAsync(request, affix, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        affix.CompanyId = await company.GetCompanyIdAsync(cancellationToken);
        db.AffixDefinitions.Add(affix);
        return await versions.SaveAndRaiseAsync(() => ApiProblems.SaveUniqueAsync(db, cancellationToken, Duplicates), [Scope(affix)], cancellationToken)
            ?? Results.Created($"/api/affixes/{affix.Id}", (await AffixWriter.SummariesAsync([affix], db, cancellationToken))[0]);
    }

    private static async Task<IResult> UpdateAsync(
        Guid id, SaveAffixDefinitionRequest request, CatalogDbContext db, EquivalenceVersions versions, CancellationToken cancellationToken)
    {
        var affix = await db.AffixDefinitions.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (affix is null)
        {
            return Results.NotFound();
        }

        if (RowVersions.IsStale(request.RowVersion, affix.RowVersion))
        {
            return ApiProblems.Conflict(StaleMessage);
        }

        var before = Scope(affix);
        if (await ApplyAsync(request, affix, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        try
        {
            return await versions.SaveAndRaiseAsync(() => ApiProblems.SaveUniqueAsync(db, cancellationToken, Duplicates), [before, Scope(affix)], cancellationToken)
                ?? Results.Ok((await AffixWriter.SummariesAsync([affix], db, cancellationToken))[0]);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblems.Conflict(StaleMessage);
        }
    }

    /// <summary>Deletes an entry; the card affixes it classified become unclassified until the recompute reads them again.</summary>
    private static async Task<IResult> DeleteAsync(Guid id, CatalogDbContext db, EquivalenceVersions versions, CancellationToken cancellationToken)
    {
        var affix = await db.AffixDefinitions.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (affix is null)
        {
            return Results.NotFound();
        }

        db.AffixDefinitions.Remove(affix);
        try
        {
            await versions.SaveAndRaiseAsync<IResult>(
                async () =>
                {
                    await db.SaveChangesAsync(cancellationToken);
                    return null;
                },
                [Scope(affix)],
                cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Results.NotFound();
        }

        return Results.NoContent();
    }

    private static EquivalenceScope Scope(AffixDefinition affix) => new(affix.CategoryId, affix.BrandId);

    private static async Task<IResult?> ApplyAsync(SaveAffixDefinitionRequest request, AffixDefinition affix, CatalogDbContext db, CancellationToken cancellationToken) =>
        await AffixWriter.ApplyAsync(request, affix, db, cancellationToken) is { } problem ? ApiProblems.Validation(problem.Field, problem.Message) : null;
}

/// <summary>The dictionary entry rules, shared by the screen and the Excel template (issue 13).</summary>
internal static class AffixWriter
{
    /// <summary>Checks the request and, when it is fine, copies it onto the entry; otherwise the field and the Turkish reason.</summary>
    public static async Task<(string Field, string Message)?> ApplyAsync(SaveAffixDefinitionRequest request, AffixDefinition affix, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var (checkedAffix, field, message) = AffixRules.Check(request.Token, request.Position, request.BrandId is not null, request.Classes, request.Effect);
        if (checkedAffix is null)
        {
            return (field!, message!);
        }

        if (!await db.Categories.AnyAsync(c => c.Id == request.CategoryId, cancellationToken))
        {
            return ("categoryId", "Kategori bulunamadı.");
        }

        if (request.BrandId is { } brand && !await db.Brands.AnyAsync(b => b.Id == brand, cancellationToken))
        {
            return ("brandId", "Marka bulunamadı.");
        }

        var description = request.Description?.Trim();
        if (description?.Length > EquivalenceRules.DescriptionLength)
        {
            return ("description", $"Açıklama en fazla {EquivalenceRules.DescriptionLength} karakter olabilir.");
        }

        affix.Token = checkedAffix.Token;
        affix.Position = request.Position;
        affix.CategoryId = request.CategoryId;
        affix.BrandId = request.BrandId;
        affix.ClassCodes = checkedAffix.ClassCodes;
        affix.Effect = request.Effect;
        affix.Description = string.IsNullOrEmpty(description) ? null : description;
        affix.IsActive = request.IsActive;
        return null;
    }

    internal static async Task<List<AffixDefinitionSummary>> SummariesAsync(
        IReadOnlyList<AffixDefinition> affixes, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var categoryIds = affixes.Select(a => a.CategoryId).Distinct().ToList();
        var brandIds = affixes.Where(a => a.BrandId is not null).Select(a => a.BrandId!.Value).Distinct().ToList();
        var categories = await db.Categories.AsNoTracking().Where(c => categoryIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        var brands = await db.Brands.AsNoTracking().Where(b => brandIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.Name, cancellationToken);
        return [.. affixes.Select(a => new AffixDefinitionSummary(
            a.Id,
            a.Token,
            a.Position,
            a.CategoryId,
            categories.GetValueOrDefault(a.CategoryId, string.Empty),
            a.BrandId,
            a.BrandId is { } b ? brands.GetValueOrDefault(b) : null,
            a.Classes,
            a.Effect,
            a.Description,
            a.IsActive,
            a.Source,
            a.RowVersion))];
    }
}
