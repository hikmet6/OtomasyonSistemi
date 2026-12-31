using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>
/// What a line of a transfer's or an order's form asks for, in base units. Two steps, because an order refuses a shelf
/// between them and the first fault of a line is the one that is named.
/// </summary>
internal static class FormLineUnits
{
    /// <summary>The first step, the card: it exists and is not serial-tracked. Otherwise the field and message of what is wrong.</summary>
    public static (ProductInfo? Product, (string Field, string Message)? Wrong) CardOf(Guid productId, IReadOnlyDictionary<Guid, ProductInfo> products) =>
        !products.TryGetValue(productId, out var product) ? (null, ("productId", productId == Guid.Empty ? "Ürünü seçin." : "Stok kartı bulunamadı."))
        : product.TrackingType == TrackingType.Serial ? (null, ("productId", StockPosting.SerialMessage))
        : (product, null);

    /// <summary>
    /// The second step, the quantity in base units: the quantity is one, the unit is the card's (none is the base unit) and the
    /// conversion fits. <paramref name="factors"/> are the additional units of the form's cards.
    /// </summary>
    public static (decimal Quantity, (string Field, string Message)? Wrong) ToBase(
        ProductInfo product, decimal entered, Guid? unitId, IReadOnlyDictionary<Guid, IReadOnlyDictionary<Guid, decimal>> factors)
    {
        if (StockQuantityRules.Check(entered) is { } wrongQuantity)
        {
            return (0, ("quantity", wrongQuantity));
        }

        var factor = 1m;
        if (unitId is { } unit && unit != product.BaseUnitId && factors.GetValueOrDefault(product.Id)?.TryGetValue(unit, out factor) != true)
        {
            return (0, ("unitId", "Bu ürün bu birimi kullanmıyor."));
        }

        var (quantity, wrongBase) = StockQuantityRules.ToBase(entered, factor, product.BaseUnitAllowsFraction);
        return (quantity, wrongBase is null ? null : ("quantity", wrongBase));
    }
}
