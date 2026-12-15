using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Excel;

/// <summary>A category as the Excel templates see it.</summary>
internal sealed record CategoryName(Guid Id, string Name, string Prefix, CodeScheme Scheme);

/// <summary>A brand or unit as the Excel templates see it.</summary>
internal sealed record DefinitionName(Guid Id, string Name, bool IsActive = true);

/// <summary>
/// Brands, categories and units by folded name (issue 13: <c>SKF</c>, <c>skf</c> and <c>Skf</c> are one brand), read once
/// per import. A category may also be written by its code prefix and a unit by its symbol. A name that fits two
/// records is ambiguous, never guessed.
/// </summary>
internal sealed class CatalogNames
{
    private readonly Dictionary<string, List<DefinitionName>> brands = [];
    private readonly Dictionary<string, List<CategoryName>> categories = [];
    private readonly Dictionary<string, List<DefinitionName>> units = [];

    public IReadOnlyDictionary<Guid, CategoryName> CategoriesById { get; private set; } = new Dictionary<Guid, CategoryName>();

    public IReadOnlyDictionary<Guid, string> BrandNamesById { get; private set; } = new Dictionary<Guid, string>();

    public IReadOnlyDictionary<Guid, string> UnitNamesById { get; private set; } = new Dictionary<Guid, string>();

    public static async Task<CatalogNames> LoadAsync(CatalogDbContext db, CancellationToken cancellationToken)
    {
        var names = new CatalogNames();
        var brandRows = await db.Brands.AsNoTracking().Select(b => new DefinitionName(b.Id, b.Name, b.IsActive)).ToListAsync(cancellationToken);
        foreach (var brand in brandRows)
        {
            Add(names.brands, brand.Name, brand);
        }

        var categoryRows = await db.Categories.AsNoTracking().Select(c => new CategoryName(c.Id, c.Name, c.CodePrefix, c.CodeScheme)).ToListAsync(cancellationToken);
        foreach (var category in categoryRows)
        {
            Add(names.categories, category.Name, category);
            Add(names.categories, category.Prefix, category);
        }

        var unitRows = await db.Units.AsNoTracking().Select(u => new { u.Id, u.Name, u.Symbol }).ToListAsync(cancellationToken);
        foreach (var unit in unitRows)
        {
            Add(names.units, unit.Name, new DefinitionName(unit.Id, unit.Name));
            Add(names.units, unit.Symbol, new DefinitionName(unit.Id, unit.Name));
        }

        names.CategoriesById = categoryRows.ToDictionary(c => c.Id);
        names.BrandNamesById = brandRows.ToDictionary(b => b.Id, b => b.Name);
        names.UnitNamesById = unitRows.ToDictionary(u => u.Id, u => u.Name);
        return names;
    }

    /// <summary>The brand, null when no brand has the name (S2 may open it), or the Turkish reason.</summary>
    public (DefinitionName? Brand, string? Problem) Brand(string text) =>
        Find(brands, text, "marka", "Tanımlar › Markalar");

    public (CategoryName? Category, string? Problem) Category(string text)
    {
        var (found, problem) = Find(categories, text, "kategori", "Tanımlar › Kategoriler");
        return found is null && problem is null ? (null, NotFound("Kategori", text, "Tanımlar › Kategoriler'e")) : (found, problem);
    }

    /// <summary>
    /// The text an export writes for a category: its name when the name reads back to this category alone, else its code
    /// prefix (names are unique only under one parent; two "Diğer" subcategories would not import back; fix round, M-9).
    /// </summary>
    public string? CategoryText(Guid categoryId) =>
        CategoriesById.GetValueOrDefault(categoryId) is not { } category ? null
        : Category(category.Name).Category?.Id == categoryId ? category.Name : category.Prefix;

    public (DefinitionName? Unit, string? Problem) Unit(string text)
    {
        var (found, problem) = Find(units, text, "birim", "Tanımlar › Birimler");
        return found is null && problem is null ? (null, NotFound("Birim", text, "Tanımlar › Birimler'e")) : (found, problem);
    }

    public static string NotFound(string what, string text, string where) =>
        $"{what} bulunamadı: '{text}' ({where} ekleyin ya da yazımı düzeltin).";

    private static (T? Found, string? Problem) Find<T>(Dictionary<string, List<T>> index, string text, string what, string where)
        where T : class
    {
        if (!index.TryGetValue(SearchText.Fold(text), out var matches))
        {
            return (null, null);
        }

        var distinct = matches.Distinct().ToList();
        return distinct.Count == 1 ? (distinct[0], null) : (null, $"'{text}' birden çok {what} adına uyuyor; adları {where} ekranında ayırın.");
    }

    private static void Add<T>(Dictionary<string, List<T>> index, string name, T value)
    {
        var key = SearchText.Fold(name);
        if (key.Length == 0)
        {
            return;
        }

        if (!index.TryGetValue(key, out var list))
        {
            index[key] = list = [];
        }

        if (!list.Contains(value))
        {
            list.Add(value);
        }
    }
}
