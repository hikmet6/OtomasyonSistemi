using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Receiving;

/// <summary>A price as a receipt line carries it: the amount per base unit, its currency and the rate, if one was written.</summary>
internal sealed record ReceiptPrice(decimal UnitPrice, string Currency, decimal? Rate)
{
    /// <summary>The price of a stored line; null when the line has none.</summary>
    public static ReceiptPrice? Of(decimal? unitPrice, string? currency, decimal? rate) =>
        unitPrice is { } amount ? new ReceiptPrice(amount, currency!, rate) : null;
}

/// <summary>
/// One price per product and lot (T2-01, K3): what a saved line costs, and what that does to its lot's other lines.
/// <see cref="Fills"/>: the price goes to those that have none. <see cref="Empties"/>: theirs is emptied too. With a
/// <see cref="Refusal"/> nothing is saved.
/// </summary>
internal sealed record ReceiptLotPrice(ReceiptPrice? Price, bool Fills, bool Empties, (string Field, string Message)? Refusal = null)
{
    /// <summary>
    /// Decides for a line with the price <paramref name="sent"/>, or with <paramref name="clear"/> an emptied one; both count
    /// only with the cost permission (<paramref name="mayCost"/>). <paramref name="own"/> is the stored line's price,
    /// <paramref name="sameLot"/> whether it stays in the lot it was read in, <paramref name="lot"/> the prices of the other
    /// lines of its product in the lot it is saved in.
    /// </summary>
    public static ReceiptLotPrice Decide(
        ReceiptPrice? sent, bool clear, bool mayCost, ReceiptPrice? own, bool sameLot, IReadOnlyCollection<ReceiptPrice?> lot)
    {
        var lotPrice = lot.FirstOrDefault(p => p is not null);
        if (mayCost && sent is not null)
        {
            return lotPrice is not null && lotPrice != sent ? Refused("unitPrice", ReceiptRules.OtherPriceMessage) : Priced(sent, empties: false);
        }

        // Emptied on purpose, by who may write it. In another lot than it was read in, the line only leaves its own price.
        var cleared = mayCost && clear && own is not null;
        var empties = cleared && sameLot;

        // No price sent (or no permission to send one): a line keeps its own price, or takes its lot's. A line moved
        // into a lot priced otherwise is refused: one batch price per product and lot holds on every save (K3).
        var kept = cleared ? null : own;
        if (kept is not null && lotPrice is not null && kept != lotPrice)
        {
            return Refused("lotNo", ReceiptRules.OnePriceMessage);
        }

        return Priced(kept ?? (empties ? null : lotPrice), empties);

        ReceiptLotPrice Priced(ReceiptPrice? price, bool empties) => new(price, Fills: price is not null && lot.Contains(null), empties);

        static ReceiptLotPrice Refused(string field, string message) => new(null, Fills: false, Empties: false, (field, message));
    }

    /// <summary>
    /// The first line priced otherwise than an earlier one of its product and lot, or null: the safety net of the control,
    /// where one product and lot opens one batch, so it carries one price (the line saves keep it so).
    /// </summary>
    public static int? FirstConflict(IReadOnlyList<GoodsReceiptLine> lines)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (lines.Take(i).Any(o => o.ProductId == line.ProductId && o.LotNo == line.LotNo
                && (o.UnitPrice != line.UnitPrice || o.Currency != line.Currency || o.Rate != line.Rate)))
            {
                return i;
            }
        }

        return null;
    }
}
