using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;

namespace Otomasyon.Web.Ui.Crm;

/// <summary>A unit a card is counted in: <paramref name="Factor"/> base units make one.</summary>
public sealed record QuoteUnit(Guid Id, string Name, decimal Factor);

/// <summary>What a line of a quote takes from a stock card.</summary>
/// <param name="Units">The base unit first.</param>
/// <param name="ListPrice">Per base unit; null when the card has none or the user may not see it.</param>
public sealed record QuoteCard(
    Guid Id, string Code, string Description, string? BrandName, bool IsActive, IReadOnlyList<QuoteUnit> Units, decimal? ListPrice, string? Currency)
{
    public static QuoteCard Of(ProductSummary card, IReadOnlyDictionary<Guid, string> units, IReadOnlyDictionary<Guid, string> brands) => new(
        card.Id, card.InternalCode, TextOf(card), brands.GetValueOrDefault(card.BrandId), card.IsActive,
        [
            .. card.Units.Where(u => u.UnitId != card.UnitId).Prepend(new ProductUnit(card.UnitId, 1m))
                .Select(u => new QuoteUnit(u.UnitId, units.GetValueOrDefault(u.UnitId) ?? "?", u.Factor)),
        ],
        card.ListPrice, card.Currency);

    public decimal? FactorOf(Guid? unit) => Units.FirstOrDefault(u => u.Id == unit)?.Factor;

    public decimal? PriceFor(Guid? unit) => ListPrice is { } price && FactorOf(unit) is { } factor ? QuoteMath.PerUnit(price, 1m, factor) : null;

    /// <summary>The full code and the name, which is often the code itself.</summary>
    private static string TextOf(ProductSummary card) =>
        card.Name.Contains(card.Designation, StringComparison.OrdinalIgnoreCase) ? card.Name : $"{card.Designation} {card.Name}".Trim();
}
