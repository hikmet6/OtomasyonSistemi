using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Catalog.Search;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog;

/// <summary>The module's 400 responses, in the standard validation-problem shape.</summary>
internal static class ApiProblems
{
    public static IResult Validation(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    public static IResult Forbidden(string message) => Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: message);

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
    /// Whether the save broke the named foreign key (or one whose name starts with it): another request deleted a row
    /// the save points to, or pointed a row at the one it deletes, between the check and the save.
    /// </summary>
    public static bool IsForeignKeyViolation(DbUpdateException exception, string constraint) =>
        exception.InnerException is SqlException { Number: 547 } sql && sql.Message.Contains(constraint, StringComparison.Ordinal);

    /// <summary>A 409 for a save another request got in the way of.</summary>
    public static IResult Conflict(string message) =>
        Results.Problem(statusCode: StatusCodes.Status409Conflict, detail: message);
}

/// <summary>Field limits shared by the definitions (units, brands, categories, attributes).</summary>
internal static class DefinitionRules
{
    public const int NameLength = 100;
    public const int SymbolLength = 20;

    /// <summary>The 400 message for a name whose search key would be empty (combining marks or invisible characters only).</summary>
    public const string OnlyMarksMessage = "Ad yalnızca işaretlerden oluşamaz.";

    /// <summary>Whether <paramref name="name"/> folds to an empty search key, so it could never be found or kept unique.</summary>
    public static bool IsOnlyMarks(string name) => SearchText.Fold(name).Length == 0;

    /// <summary>The trimmed text, or null when it is empty or longer than <paramref name="maxLength"/>.</summary>
    public static string? Text(string? text, int maxLength)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        return trimmed.Length == 0 || trimmed.Length > maxLength ? null : trimmed;
    }

    /// <summary>
    /// The rows whose name search key contains the folded <paramref name="q"/> (<see cref="SearchText.Fold(string?)"/>), so
    /// "timken" finds "TİMKEN"; all rows when <paramref name="q"/> is blank, none when it is made only of marks.
    /// </summary>
    public static IQueryable<T> NameContains<T>(IQueryable<T> rows, string? q)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(q))
        {
            return rows;
        }

        var folded = SearchText.Fold(q);
        return folded.Length == 0 ? rows.Where(_ => false) : rows.Where(r => EF.Property<string>(r, nameof(Brand.NameSearchKey)).Contains(folded));
    }
}

/// <summary>Units (Birim) and brands (Marka).</summary>
internal static class DefinitionEndpoints
{
    public const string FractionLockedMessage = "Bu birimdeki kartların stoğunda ya da hareketlerinde kesirli miktar var; ondalık izni kaldırılamaz.";

    private const string StaleUnitMessage = "Birim siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";

    private const string StaleBrandMessage = "Marka siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";

    private static readonly ApiProblems.UniqueIndex DuplicateUnitName = new("IX_Units_CompanyId_NameSearchKey", "name", "Bu adla bir birim zaten var.");
    private static readonly ApiProblems.UniqueIndex DuplicateBrandName = new("IX_Brands_CompanyId_NameSearchKey", "name", "Bu adla bir marka zaten var.");

    public static void Map(IEndpointRouteBuilder api)
    {
        var view = PermissionPolicy.For(CatalogPermissions.ProductsView);
        var manage = PermissionPolicy.For(CatalogPermissions.DefinitionsManage);

        var units = api.MapGroup("/units");
        units.MapGet("/", ListUnitsAsync).RequireAuthorization(view);
        units.MapPost("/", CreateUnitAsync).RequireAuthorization(manage).PublishesReferenceData();
        units.MapPut("/{id:guid}", UpdateUnitAsync).RequireAuthorization(manage).PublishesReferenceData();

        var brands = api.MapGroup("/brands");
        brands.MapGet("/", ListBrandsAsync).RequireAuthorization(view);
        brands.MapPost("/", CreateBrandAsync).RequireAuthorization(manage).PublishesReferenceData();
        brands.MapPut("/{id:guid}", UpdateBrandAsync).RequireAuthorization(manage).PublishesReferenceData();
    }

    /// <summary>Lists the units by name; <c>q</c> keeps those whose folded name contains the folded text.</summary>
    internal static async Task<IResult> ListUnitsAsync(string? q, CatalogDbContext db, CancellationToken cancellationToken) =>
        Results.Ok((await DefinitionRules.NameContains(db.Units.AsNoTracking(), q).OrderBy(u => u.Name).ToListAsync(cancellationToken)).Select(ToSummary).ToList());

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
        return await ApiProblems.SaveUniqueAsync(db, cancellationToken, DuplicateUnitName)
            ?? Results.Created($"/api/units/{unit.Id}", ToSummary(unit));
    }

    private static async Task<IResult> UpdateUnitAsync(
        Guid id, SaveUnitRequest request, CatalogDbContext db, IStockUsage stockUsage, CancellationToken cancellationToken)
    {
        var unit = await db.Units.SingleOrDefaultAsync(u => u.Id == id, cancellationToken);
        if (unit is null)
        {
            return Results.NotFound();
        }

        if (RowVersions.IsStale(request.RowVersion, unit.RowVersion))
        {
            return ApiProblems.Conflict(StaleUnitMessage);
        }

        // A fractional balance in a unit that turned whole could never leave the shelf (S4): once a card whose base
        // unit this is holds or moved a quantity that is not whole, the unit keeps taking fractions. A wrong tick on a
        // whole unit (Çift, Takım) can be taken back while only whole quantities exist. Turning it on is always allowed.
        // Known gap (review N-1): a card's very first fractional posting racing this check is not locked out.
        if (unit.AllowsFraction && !request.AllowsFraction)
        {
            var cards = await db.Products.AsNoTracking().Where(p => p.UnitId == id).Select(p => p.Id).ToListAsync(cancellationToken);
            if (cards.Count > 0 && await stockUsage.AnyHasFractionalQuantityAsync(cards, cancellationToken))
            {
                return ApiProblems.Validation("allowsFraction", FractionLockedMessage);
            }
        }

        if (Apply(request, unit) is { } problem)
        {
            return problem;
        }

        try
        {
            return await ApiProblems.SaveUniqueAsync(db, cancellationToken, DuplicateUnitName) ?? Results.Ok(ToSummary(unit));
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblems.Conflict(StaleUnitMessage);
        }
    }

    private static IResult? Apply(SaveUnitRequest request, Unit unit)
    {
        var name = DefinitionRules.Text(request.Name, DefinitionRules.NameLength);
        if (name is null)
        {
            return ApiProblems.Validation("name", $"Ad gerekli ve en fazla {DefinitionRules.NameLength} karakter olabilir.");
        }

        if (DefinitionRules.IsOnlyMarks(name))
        {
            return ApiProblems.Validation("name", DefinitionRules.OnlyMarksMessage);
        }

        var symbol = DefinitionRules.Text(request.Symbol, DefinitionRules.SymbolLength);
        if (symbol is null)
        {
            return ApiProblems.Validation("symbol", $"Simge gerekli ve en fazla {DefinitionRules.SymbolLength} karakter olabilir.");
        }

        unit.Name = name;
        unit.Symbol = symbol;
        unit.AllowsFraction = request.AllowsFraction;
        return null;
    }

    private static UnitSummary ToSummary(Unit unit) => new(unit.Id, unit.Name, unit.Symbol, unit.AllowsFraction, unit.RowVersion);

    /// <summary>Lists the brands by name; <c>q</c> keeps those whose folded name contains the folded text.</summary>
    internal static async Task<IResult> ListBrandsAsync(string? q, CatalogDbContext db, CancellationToken cancellationToken) =>
        Results.Ok((await DefinitionRules.NameContains(db.Brands.AsNoTracking(), q).OrderBy(b => b.Name).ToListAsync(cancellationToken)).Select(ToSummary).ToList());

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
        return await ApiProblems.SaveUniqueAsync(db, cancellationToken, DuplicateBrandName)
            ?? Results.Created($"/api/brands/{brand.Id}", ToSummary(brand));
    }

    /// <summary>
    /// A new name re-keys the brand's cards: the brand name written in front of a code is dropped when it is read
    /// (review 07 M1).
    /// </summary>
    private static async Task<IResult> UpdateBrandAsync(
        Guid id, SaveBrandRequest request, CatalogDbContext db, Equivalence.EquivalenceVersions versions, CancellationToken cancellationToken)
    {
        var brand = await db.Brands.SingleOrDefaultAsync(b => b.Id == id, cancellationToken);
        if (brand is null)
        {
            return Results.NotFound();
        }

        if (RowVersions.IsStale(request.RowVersion, brand.RowVersion))
        {
            return ApiProblems.Conflict(StaleBrandMessage);
        }

        var name = brand.Name;
        if (Apply(request, brand) is { } problem)
        {
            return problem;
        }

        Task<IResult?> Save() => ApiProblems.SaveUniqueAsync(db, cancellationToken, DuplicateBrandName);
        try
        {
            var saved = string.Equals(name, brand.Name, StringComparison.Ordinal)
                ? await Save()
                : await versions.SaveAndRaiseAsync(Save, [new Equivalence.EquivalenceScope(null, brand.Id)], cancellationToken);
            return saved ?? Results.Ok(ToSummary(brand));
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblems.Conflict(StaleBrandMessage);
        }
    }

    private static IResult? Apply(SaveBrandRequest request, Brand brand)
    {
        var name = DefinitionRules.Text(request.Name, DefinitionRules.NameLength);
        if (name is null)
        {
            return ApiProblems.Validation("name", $"Ad gerekli ve en fazla {DefinitionRules.NameLength} karakter olabilir.");
        }

        if (DefinitionRules.IsOnlyMarks(name))
        {
            return ApiProblems.Validation("name", DefinitionRules.OnlyMarksMessage);
        }

        brand.Name = name;
        brand.IsActive = request.IsActive;
        return null;
    }

    private static BrandSummary ToSummary(Brand brand) => new(brand.Id, brand.Name, brand.IsActive, brand.RowVersion);
}
