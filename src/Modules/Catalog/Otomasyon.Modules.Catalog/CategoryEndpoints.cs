using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Catalog;

/// <summary>Field limits and rules of a category and its attribute template.</summary>
internal static partial class CategoryRules
{
    public const int PrefixMinLength = 2;
    public const int PrefixMaxLength = 6;
    public const int MaxAttributes = 30;
    public const int MinTargetMonths = 1;
    public const int MaxTargetMonths = 120;

    [GeneratedRegex(@"^[A-Z][A-Z0-9]*$", RegexOptions.CultureInvariant)]
    public static partial Regex PrefixFormat();
}

/// <summary>The category tree with its attribute template (Özellik Şablonu).</summary>
internal static class CategoryEndpoints
{
    private static readonly ApiProblems.UniqueIndex DuplicatePrefix =
        new("IX_Categories_CompanyId_CodePrefix", "codePrefix", "Bu önekle bir kategori zaten var.");

    public static void Map(IEndpointRouteBuilder api)
    {
        var categories = api.MapGroup("/categories");
        categories.MapGet("/", ListAsync).RequireAuthorization(PermissionPolicy.For(CatalogPermissions.ProductsView));

        var manage = categories.MapGroup("").RequireAuthorization(PermissionPolicy.For(CatalogPermissions.DefinitionsManage));
        manage.MapPost("/", CreateAsync);
        manage.MapPut("/{id:guid}", UpdateAsync);
    }

    /// <summary>Lists the categories by name; <c>q</c> keeps those whose folded name contains the folded text.</summary>
    private static async Task<IResult> ListAsync(string? q, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var categories = await DefinitionRules.NameContains(db.Categories.AsNoTracking(), q).Include(c => c.Attributes).OrderBy(c => c.Name).ToListAsync(cancellationToken);
        return Results.Ok(categories.Select(ToSummary).ToList());
    }

    private static async Task<IResult> CreateAsync(
        SaveCategoryRequest request, CatalogDbContext db, ICompanyDirectory company, CancellationToken cancellationToken)
    {
        var category = new Category { Id = Guid.CreateVersion7() };
        if (await ApplyAsync(request, category, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        category.CompanyId = await company.GetCompanyIdAsync(cancellationToken);
        db.Categories.Add(category);
        db.CategoryCounters.Add(new CategoryCounter { CategoryId = category.Id });
        return await ApiProblems.SaveUniqueAsync(db, cancellationToken, DuplicatePrefix)
            ?? Results.Created($"/api/categories/{category.Id}", ToSummary(category));
    }

    private static async Task<IResult> UpdateAsync(Guid id, SaveCategoryRequest request, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var category = await db.Categories.Include(c => c.Attributes).SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (category is null)
        {
            return Results.NotFound();
        }

        if (await ApplyAsync(request, category, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        return await ApiProblems.SaveUniqueAsync(db, cancellationToken, DuplicatePrefix)
            ?? Results.Ok(ToSummary(category));
    }

    /// <summary>Checks the request and, when it is fine, copies it onto the category (and its template); otherwise returns the 400.</summary>
    private static async Task<IResult?> ApplyAsync(SaveCategoryRequest request, Category category, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var isNew = db.Entry(category).State == EntityState.Detached;

        var name = DefinitionRules.Text(request.Name, DefinitionRules.NameLength);
        if (name is null)
        {
            return ApiProblems.Validation("name", $"Ad gerekli ve en fazla {DefinitionRules.NameLength} karakter olabilir.");
        }

        if (DefinitionRules.IsOnlyMarks(name))
        {
            return ApiProblems.Validation("name", DefinitionRules.OnlyMarksMessage);
        }

        // The invariant culture keeps an i an I; Turkish casing would turn it into İ.
        var prefix = (request.CodePrefix ?? string.Empty).Trim().ToUpperInvariant();
        if (prefix.Length is < CategoryRules.PrefixMinLength or > CategoryRules.PrefixMaxLength || !CategoryRules.PrefixFormat().IsMatch(prefix))
        {
            return ApiProblems.Validation(
                "codePrefix",
                $"Kod öneki {CategoryRules.PrefixMinLength}-{CategoryRules.PrefixMaxLength} karakter olmalı; harfle başlamalı ve yalnızca harf (A-Z) ve rakam içermeli.");
        }

        if (!isNew && prefix != category.CodePrefix && await db.Products.AnyAsync(p => p.CategoryId == category.Id, cancellationToken))
        {
            return ApiProblems.Validation("codePrefix", "Kategoride stok kartı varken kod öneki değiştirilemez.");
        }

        if (request.TargetMonths is < CategoryRules.MinTargetMonths or > CategoryRules.MaxTargetMonths)
        {
            return ApiProblems.Validation(
                "targetMonths", $"Hedef ay {CategoryRules.MinTargetMonths} ile {CategoryRules.MaxTargetMonths} arasında olmalı.");
        }

        if (!Enum.IsDefined(request.EquivalenceMode))
        {
            return ApiProblems.Validation("equivalenceMode", "Eşdeğerlik modu Otomatik ya da Elle olmalı.");
        }

        if (!Enum.IsDefined(request.CodeScheme))
        {
            return ApiProblems.Validation("codeScheme", "Kod şeması Standart ya da Kayış olmalı.");
        }

        // A base code's canonical code (and its belt dimensions) were read by the old scheme.
        if (!isNew && request.CodeScheme != category.CodeScheme && await db.BaseCodes.AnyAsync(b => b.CategoryId == category.Id, cancellationToken))
        {
            return ApiProblems.Validation("codeScheme", "Ana kodu olan kategorinin kod şeması değiştirilemez.");
        }

        if (request.ParentId is { } parentId && await ParentProblemAsync(category.Id, parentId, db, cancellationToken) is { } parentProblem)
        {
            return ApiProblems.Validation("parentId", parentProblem);
        }

        var attributes = request.Attributes ?? [];
        if (attributes.Count > CategoryRules.MaxAttributes)
        {
            return ApiProblems.Validation("attributes", $"Bir kategoride en çok {CategoryRules.MaxAttributes} özellik olabilir.");
        }

        var rows = new List<(SaveAttributeRequest Request, string Name, string? Unit)>();
        foreach (var attribute in attributes)
        {
            var attributeName = DefinitionRules.Text(attribute.Name, DefinitionRules.NameLength);
            if (attributeName is null)
            {
                return ApiProblems.Validation("attributes", $"Özellik adı gerekli ve en fazla {DefinitionRules.NameLength} karakter olabilir.");
            }

            if (rows.Any(r => string.Equals(r.Name, attributeName, StringComparison.OrdinalIgnoreCase)))
            {
                return ApiProblems.Validation("attributes", $"\"{attributeName}\" özelliği birden çok kez yazılmış.");
            }

            var unit = string.IsNullOrWhiteSpace(attribute.Unit) ? null : attribute.Unit.Trim();
            if (unit?.Length > DefinitionRules.SymbolLength)
            {
                return ApiProblems.Validation("attributes", $"Özellik birimi en fazla {DefinitionRules.SymbolLength} karakter olabilir.");
            }

            if (!Enum.IsDefined(attribute.ValueType))
            {
                return ApiProblems.Validation("attributes", "Özellik tipi Sayı ya da Metin olmalı.");
            }

            if (attribute.Id is { } attributeId && category.Attributes.All(a => a.Id != attributeId))
            {
                return ApiProblems.Validation("attributes", "Özellik bu kategoriye ait değil.");
            }

            rows.Add((attribute, attributeName, unit));
        }

        var keptIds = rows.Where(r => r.Request.Id is not null).Select(r => r.Request.Id!.Value).ToHashSet();
        var removed = category.Attributes.Where(a => !keptIds.Contains(a.Id)).ToList();
        if (removed.Count > 0)
        {
            var removedIds = removed.Select(a => a.Id).ToList();
            if (await db.BaseCodeValues.AnyAsync(v => removedIds.Contains(v.AttributeId), cancellationToken))
            {
                return ApiProblems.Validation("attributes", "Ana kod değeri olan bir özellik şablondan çıkarılamaz.");
            }
        }

        category.Name = name;
        category.CodePrefix = prefix;
        category.ParentId = request.ParentId;
        category.TracksStorageCondition = request.TracksStorageCondition;
        category.TargetMonths = request.TargetMonths;
        category.EquivalenceMode = request.EquivalenceMode;
        category.CodeScheme = request.CodeScheme;

        foreach (var attribute in removed)
        {
            category.Attributes.Remove(attribute);
            db.AttributeDefinitions.Remove(attribute);
        }

        for (var order = 0; order < rows.Count; order++)
        {
            var (row, attributeName, unit) = rows[order];
            var attribute = row.Id is { } id ? category.Attributes.Single(a => a.Id == id) : null;
            if (attribute is null)
            {
                attribute = new AttributeDefinition { Id = Guid.CreateVersion7(), CategoryId = category.Id };
                category.Attributes.Add(attribute);
            }

            // A template with values already entered keeps what kind of value each attribute holds.
            if (attribute.ValueType != row.ValueType && row.Id is not null
                && await db.BaseCodeValues.AnyAsync(v => v.AttributeId == attribute.Id, cancellationToken))
            {
                return ApiProblems.Validation("attributes", $"\"{attributeName}\" özelliğinin değeri girilmiş; tipi değiştirilemez.");
            }

            attribute.Name = attributeName;
            attribute.Unit = unit;
            attribute.ValueType = row.ValueType;
            attribute.IncludedInBaseCode = row.IncludedInBaseCode;
            attribute.IsSearchable = row.IsSearchable;
            attribute.SortOrder = order;
        }

        return null;
    }

    /// <summary>Why the category cannot sit under that parent, or null when it can.</summary>
    private static async Task<string?> ParentProblemAsync(Guid categoryId, Guid parentId, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var parents = await db.Categories.AsNoTracking().Select(c => new { c.Id, c.ParentId }).ToDictionaryAsync(c => c.Id, c => c.ParentId, cancellationToken);
        if (!parents.ContainsKey(parentId))
        {
            return "Üst kategori bulunamadı.";
        }

        // Walk up from the new parent: meeting the category itself would close a loop.
        for (Guid? current = parentId; current is { } id; current = parents.GetValueOrDefault(id))
        {
            if (id == categoryId)
            {
                return "Bir kategori kendisinin ya da alt kategorilerinin altına taşınamaz.";
            }
        }

        return null;
    }

    internal static CategorySummary ToSummary(Category c) =>
        new(c.Id, c.ParentId, c.Name, c.CodePrefix, c.TracksStorageCondition, c.TargetMonths, c.EquivalenceMode,
            [.. c.Attributes.OrderBy(a => a.SortOrder).Select(a => new AttributeDefinitionInfo(a.Id, a.Name, a.Unit, a.ValueType, a.IncludedInBaseCode, a.IsSearchable))],
            c.CodeScheme);
}
