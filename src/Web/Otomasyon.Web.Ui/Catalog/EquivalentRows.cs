using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.Web.Ui.Catalog;

/// <summary>How the "Eşdeğerler" panel of the product card groups and counts what was found.</summary>
public static class EquivalentRows
{
    public static IEnumerable<(string Title, IReadOnlyList<EquivalentProduct> Rows)> Lists(ProductEquivalents found) =>
        [("Eşdeğer", found.Exact), ("Koşullu", found.Conditional), ("Grup", found.Group)];

    /// <summary>The lists of one reading of a card that reads two ways.</summary>
    public static IEnumerable<(string Title, IReadOnlyList<EquivalentProduct> Rows)> Lists(EquivalentReading reading) =>
        [("Eşdeğer", reading.Exact), ("Koşullu", reading.Conditional)];

    /// <summary>Whether a list came as long as the server sends at most, so there may be more.</summary>
    public static bool Cut(ProductEquivalents found) =>
        Lists(found).Concat((found.Readings ?? []).SelectMany(Lists)).Any(l => l.Rows.Count >= CatalogLists.Equivalents);

    public static int Count(ProductEquivalents found) =>
        found.Exact.Count + found.Conditional.Count + found.Group.Count
        + (found.Readings ?? []).Sum(r => r.Exact.Count + r.Conditional.Count);
}
