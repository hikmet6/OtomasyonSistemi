using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Catalog;

/// <summary>The module's 400 responses, in the standard validation-problem shape.</summary>
internal static class ApiProblems
{
    public static IResult Validation(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    /// <summary>One unique index and the validation error its violation stands for.</summary>
    public sealed record UniqueIndex(string Name, string Field, string Message);

    /// <summary>
    /// Saves, turning a violation of one of the named unique indexes into its validation error; a violation
    /// of any other index is a bug or a race that should not be dressed up, so it is rethrown.
    /// </summary>
    public static async Task<IResult?> SaveUniqueAsync(DbContext db, CancellationToken cancellationToken, params UniqueIndex[] indexes)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 } sql
            && indexes.Any(i => sql.Message.Contains(i.Name, StringComparison.Ordinal)))
        {
            var index = indexes.First(i => ((SqlException)exception.InnerException).Message.Contains(i.Name, StringComparison.Ordinal));
            return Validation(index.Field, index.Message);
        }
    }

    /// <summary>
    /// Saves, turning a unique-index violation (another request took the same value between the check and the
    /// save) into the validation error for <paramref name="field"/>; null when the save worked.
    /// </summary>
    public static async Task<IResult?> SaveUniqueAsync(DbContext db, string field, string message, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return Validation(field, message);
        }
    }
}

/// <summary>Field limits shared by the definitions (units, brands, categories, attributes).</summary>
internal static class DefinitionRules
{
    public const int NameLength = 100;
    public const int SymbolLength = 20;

    /// <summary>The trimmed text, or null when it is empty or longer than <paramref name="maxLength"/>.</summary>
    public static string? Text(string? text, int maxLength)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        return trimmed.Length == 0 || trimmed.Length > maxLength ? null : trimmed;
    }
}

/// <summary>Units (Birim) and brands (Marka).</summary>
internal static class DefinitionEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var view = PermissionPolicy.For(CatalogPermissions.ProductsView);
        var manage = PermissionPolicy.For(CatalogPermissions.DefinitionsManage);

        var units = api.MapGroup("/units");
        units.MapGet("/", ListUnitsAsync).RequireAuthorization(view);
        units.MapPost("/", CreateUnitAsync).RequireAuthorization(manage);
        units.MapPut("/{id:guid}", UpdateUnitAsync).RequireAuthorization(manage);

        var brands = api.MapGroup("/brands");
        brands.MapGet("/", ListBrandsAsync).RequireAuthorization(view);
        brands.MapPost("/", CreateBrandAsync).RequireAuthorization(manage);
        brands.MapPut("/{id:guid}", UpdateBrandAsync).RequireAuthorization(manage);
    }

    private static async Task<IResult> ListUnitsAsync(CatalogDbContext db, CancellationToken cancellationToken) =>
        Results.Ok((await db.Units.AsNoTracking().OrderBy(u => u.Name).ToListAsync(cancellationToken)).Select(ToSummary).ToList());

    private static async Task<IResult> CreateUnitAsync(
        SaveUnitRequest request, CatalogDbContext db, ICompanyDirectory company, CancellationToken cancellationToken)
    {
        var unit = new Unit { Id = Guid.CreateVersion7() };
        if (Apply(request, unit) is { } problem)
        {
            return problem;
        }

        unit.CompanyId = await company.GetCompanyIdAsync(cancellationToken);
        db.Units.Add(unit);
        return await ApiProblems.SaveUniqueAsync(db, "name", "Bu adla bir birim zaten var.", cancellationToken)
            ?? Results.Created($"/api/units/{unit.Id}", ToSummary(unit));
    }

    private static async Task<IResult> UpdateUnitAsync(Guid id, SaveUnitRequest request, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var unit = await db.Units.SingleOrDefaultAsync(u => u.Id == id, cancellationToken);
        if (unit is null)
        {
            return Results.NotFound();
        }

        if (Apply(request, unit) is { } problem)
        {
            return problem;
        }

        return await ApiProblems.SaveUniqueAsync(db, "name", "Bu adla bir birim zaten var.", cancellationToken)
            ?? Results.Ok(ToSummary(unit));
    }

    private static IResult? Apply(SaveUnitRequest request, Unit unit)
    {
        var name = DefinitionRules.Text(request.Name, DefinitionRules.NameLength);
        if (name is null)
        {
            return ApiProblems.Validation("name", $"Ad gerekli ve en fazla {DefinitionRules.NameLength} karakter olabilir.");
        }

        var symbol = DefinitionRules.Text(request.Symbol, DefinitionRules.SymbolLength);
        if (symbol is null)
        {
            return ApiProblems.Validation("symbol", $"Simge gerekli ve en fazla {DefinitionRules.SymbolLength} karakter olabilir.");
        }

        unit.Name = name;
        unit.Symbol = symbol;
        return null;
    }

    private static UnitSummary ToSummary(Unit unit) => new(unit.Id, unit.Name, unit.Symbol);

    private static async Task<IResult> ListBrandsAsync(CatalogDbContext db, CancellationToken cancellationToken) =>
        Results.Ok((await db.Brands.AsNoTracking().OrderBy(b => b.Name).ToListAsync(cancellationToken)).Select(ToSummary).ToList());

    private static async Task<IResult> CreateBrandAsync(
        SaveBrandRequest request, CatalogDbContext db, ICompanyDirectory company, CancellationToken cancellationToken)
    {
        var brand = new Brand { Id = Guid.CreateVersion7() };
        if (Apply(request, brand) is { } problem)
        {
            return problem;
        }

        brand.CompanyId = await company.GetCompanyIdAsync(cancellationToken);
        db.Brands.Add(brand);
        return await ApiProblems.SaveUniqueAsync(db, "name", "Bu adla bir marka zaten var.", cancellationToken)
            ?? Results.Created($"/api/brands/{brand.Id}", ToSummary(brand));
    }

    private static async Task<IResult> UpdateBrandAsync(Guid id, SaveBrandRequest request, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var brand = await db.Brands.SingleOrDefaultAsync(b => b.Id == id, cancellationToken);
        if (brand is null)
        {
            return Results.NotFound();
        }

        if (Apply(request, brand) is { } problem)
        {
            return problem;
        }

        return await ApiProblems.SaveUniqueAsync(db, "name", "Bu adla bir marka zaten var.", cancellationToken)
            ?? Results.Ok(ToSummary(brand));
    }

    private static IResult? Apply(SaveBrandRequest request, Brand brand)
    {
        var name = DefinitionRules.Text(request.Name, DefinitionRules.NameLength);
        if (name is null)
        {
            return ApiProblems.Validation("name", $"Ad gerekli ve en fazla {DefinitionRules.NameLength} karakter olabilir.");
        }

        brand.Name = name;
        brand.IsActive = request.IsActive;
        return null;
    }

    private static BrandSummary ToSummary(Brand brand) => new(brand.Id, brand.Name, brand.IsActive);
}
