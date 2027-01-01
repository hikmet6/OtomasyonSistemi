using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>
/// The sale price of one product of a movement (T2-04, K25): the one that stands, per base unit, and what it comes from:
/// the prices its ledger lines were written with and the corrections, the oldest first.
/// </summary>
internal sealed record SaleProductPrice(
    SalePrice Current, IReadOnlyList<SaleLinePrice> Written, IReadOnlyList<SalePriceCorrection> Corrections)
{
    /// <summary>The exchange rates that stand, one entry for each foreign currency.</summary>
    public IReadOnlyList<SaleRate> Rates { get; } = SalePriceRules.Rates(Written, SalePriceReader.Of(Corrections));

    public bool HasPrice => Corrections.Count > 0 || Written.Any(l => l.UnitPrice is not null);

    /// <summary>The lines carry different prices and no correction has replaced them.</summary>
    public bool IsMixed => Current.UnitPrice is null && HasPrice;
}

/// <summary>
/// Reads the sale price that stands from the module's own tables. Whether the caller may see it is the endpoint's to ask:
/// nothing here goes to a user without the price permission.
/// </summary>
internal static class SalePriceReader
{
    private static readonly SaleProductPrice None = new(new SalePrice(null, null, null, 0), [], []);

    public static async Task<IReadOnlyDictionary<(Guid MovementId, Guid ProductId), SaleProductPrice>> ReadAsync(
        InventoryDbContext db, IProductCatalog catalog, IReadOnlyCollection<Guid> movementIds, CancellationToken cancellationToken)
    {
        var lines = await db.StockMovementLines.AsNoTracking()
            .Where(l => movementIds.Contains(l.MovementId))
            .OrderBy(l => l.LineNo)
            .Select(l => new { l.MovementId, l.ProductId, l.Quantity, l.EnteredQuantity, l.EnteredUnitId, l.UnitPrice, l.PriceCurrency, l.PriceRate })
            .ToListAsync(cancellationToken);
        var corrections = (await db.SalePriceCorrections.AsNoTracking()
            .Where(c => movementIds.Contains(c.MovementId))
            .OrderBy(c => c.Sequence)
            .ToListAsync(cancellationToken)).ToLookup(c => (c.MovementId, c.ProductId));

        // A line split over balances may keep its unit but not its entered quantity: the card then says what the unit is.
        var unsaid = lines.Where(l => l.EnteredUnitId is not null && l.EnteredQuantity is null or 0m).Select(l => l.ProductId).Distinct().ToList();
        var units = unsaid.Count == 0
            ? new Dictionary<Guid, IReadOnlyDictionary<Guid, decimal>>()
            : await catalog.GetUnitFactorsAsync(unsaid, cancellationToken);

        return lines
            .GroupBy(l => (l.MovementId, l.ProductId))
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var written = g.Select(l => new SaleLinePrice(
                        l.UnitPrice, l.PriceCurrency, l.PriceRate, Factor(l.ProductId, l.Quantity, l.EnteredQuantity, l.EnteredUnitId), l.Quantity)).ToList();
                    var corrected = corrections[g.Key].ToList();
                    return new SaleProductPrice(
                        SalePriceRules.Current(written, Of(corrected)),
                        written,
                        corrected);
                });

        decimal Factor(Guid productId, decimal quantity, decimal? entered, Guid? unitId) =>
            unitId is not { } unit ? 1m
            : entered is > 0m ? quantity / entered.Value
            : units.GetValueOrDefault(productId)?.GetValueOrDefault(unit, 1m) ?? 1m;
    }

    /// <summary>
    /// The movements that still count with a price that stands in a foreign currency and has no exchange rate, one entry for each such
    /// line or correction: <see cref="SalePriceRules.Rates"/> in SQL, for the list of slips, its filter and its file.
    /// </summary>
    public static IQueryable<Guid> LackingRate(this InventoryDbContext db)
    {
        var all = db.SalePriceCorrections.AsNoTracking();
        var prices = all.Where(c => !c.RateOnly);
        var alone = all.Where(c => c.RateOnly);
        var written = db.StockMovementLines.AsNoTracking()
            .Where(l => l.UnitPrice != null && l.PriceCurrency != null && l.PriceCurrency != "" && l.PriceCurrency != CurrencyRules.Default
                && !prices.Any(p => p.MovementId == l.MovementId && p.ProductId == l.ProductId)
                && (l.PriceRate == null || alone.Any(c => c.MovementId == l.MovementId && c.ProductId == l.ProductId && c.Currency == l.PriceCurrency))
                && !alone.Any(c => c.MovementId == l.MovementId && c.ProductId == l.ProductId && c.Currency == l.PriceCurrency && c.Rate != null
                    && !alone.Any(later => later.MovementId == c.MovementId && later.ProductId == c.ProductId && later.Currency == c.Currency && later.Sequence > c.Sequence)))
            .Select(l => l.MovementId);
        var corrected = prices
            .Where(p => p.Currency != CurrencyRules.Default
                && !prices.Any(later => later.MovementId == p.MovementId && later.ProductId == p.ProductId && later.Sequence > p.Sequence)
                && (p.Rate == null || alone.Any(c => c.MovementId == p.MovementId && c.ProductId == p.ProductId && c.Currency == p.Currency && c.Sequence > p.Sequence))
                && !alone.Any(c => c.MovementId == p.MovementId && c.ProductId == p.ProductId && c.Currency == p.Currency && c.Sequence > p.Sequence && c.Rate != null
                    && !alone.Any(later => later.MovementId == c.MovementId && later.ProductId == c.ProductId && later.Currency == c.Currency && later.Sequence > c.Sequence)))
            .Select(p => p.MovementId);
        return written.Concat(corrected).Where(id => !db.StockMovements.Any(m => m.ReversesMovementId == id));
    }

    /// <summary>The stored writes as the rules read them.</summary>
    public static IReadOnlyCollection<SaleCorrection> Of(IEnumerable<SalePriceCorrection> corrections) =>
        [.. corrections.Select(c => new SaleCorrection(c.Sequence, c.UnitPrice, c.Currency, c.Rate, c.RateOnly))];

    /// <summary>The price of a product of a movement in what <see cref="ReadAsync"/> read; none when it is not in it.</summary>
    public static SaleProductPrice Of(
        this IReadOnlyDictionary<(Guid MovementId, Guid ProductId), SaleProductPrice> prices, Guid movementId, Guid productId) =>
        prices.GetValueOrDefault((movementId, productId)) ?? None;
}
