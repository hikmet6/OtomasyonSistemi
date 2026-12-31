using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Receiving;

namespace Otomasyon.Modules.Inventory.Tests.Receiving;

/// <summary>
/// One price per product and lot (T2-01, K3): what a saved line costs, whether that price fills or empties its lot's other
/// lines, and which field is refused. The same table runs through the API in the integration tests.
/// </summary>
public sealed class ReceiptLotPriceTests
{
    private static readonly Guid Bearing = Guid.NewGuid();

    // The line's own price ("-": none, as on a new line), whether it stays in its lot, the lot's other line ("none", "-"
    // without a price, or its price). Then the outcome ("fills", "empties" or the field refused): without the cost
    // permission (whatever is sent), and with it for nothing sent, emptied, 10 sent, 12 sent.
    [Theory]
    [InlineData("-", true, "none", "-", "-", "-", "10", "12")]
    [InlineData("-", true, "-", "-", "-", "-", "10 fills", "12 fills")]
    [InlineData("-", true, "10", "10", "10", "10", "10", "unitPrice")]
    [InlineData("-", true, "12", "12", "12", "12", "unitPrice", "12")]
    [InlineData("-", false, "none", "-", "-", "-", "10", "12")]
    [InlineData("-", false, "-", "-", "-", "-", "10 fills", "12 fills")]
    [InlineData("-", false, "10", "10", "10", "10", "10", "unitPrice")]
    [InlineData("-", false, "12", "12", "12", "12", "unitPrice", "12")]
    [InlineData("10", true, "none", "10", "10", "- empties", "10", "12")]
    [InlineData("10", true, "-", "10 fills", "10 fills", "- empties", "10 fills", "12 fills")]
    [InlineData("10", true, "10", "10", "10", "- empties", "10", "unitPrice")]
    [InlineData("10", true, "12", "lotNo", "lotNo", "- empties", "unitPrice", "12")]
    [InlineData("10", false, "none", "10", "10", "-", "10", "12")]
    [InlineData("10", false, "-", "10 fills", "10 fills", "-", "10 fills", "12 fills")]
    [InlineData("10", false, "10", "10", "10", "10", "10", "unitPrice")]
    [InlineData("10", false, "12", "lotNo", "lotNo", "12", "unitPrice", "12")]
    public void A_line_gets_the_one_price_of_its_lot(
        string own, bool sameLot, string lot, string without, string nothing, string emptied, string ten, string twelve)
    {
        foreach (var clear in new[] { false, true })
        {
            Assert.Equal(without, Outcome(null, clear, mayCost: false));
            Assert.Equal(without, Outcome("10", clear, mayCost: false));
            Assert.Equal(without, Outcome("12", clear, mayCost: false));
            Assert.Equal(clear ? emptied : nothing, Outcome(null, clear, mayCost: true));
            Assert.Equal(ten, Outcome("10", clear, mayCost: true));
            Assert.Equal(twelve, Outcome("12", clear, mayCost: true));
        }

        string Outcome(string? sent, bool clear, bool mayCost)
        {
            var decided = ReceiptLotPrice.Decide(Lira(sent), clear, mayCost, Lira(own), sameLot, lot == "none" ? [] : [Lira(lot)]);
            if (decided.Refusal is { } refusal)
            {
                Assert.Equal(refusal.Field == "lotNo" ? ReceiptRules.OnePriceMessage : ReceiptRules.OtherPriceMessage, refusal.Message);
                Assert.Equal((null, false, false), (decided.Price, decided.Fills, decided.Empties));
                return refusal.Field;
            }

            return $"{decided.Price?.UnitPrice.ToString("0") ?? "-"}{(decided.Fills ? " fills" : "")}{(decided.Empties ? " empties" : "")}";
        }
    }

    [Fact]
    public void A_lot_costs_what_its_first_priced_line_does_and_the_others_are_filled()
    {
        var decided = ReceiptLotPrice.Decide(null, clear: false, mayCost: false, own: null, sameLot: false, [null, Lira("12"), null]);

        Assert.Equal(new ReceiptLotPrice(Lira("12"), Fills: true, Empties: false), decided);
    }

    [Theory]
    [InlineData("EUR", 35)]
    [InlineData("USD", 36)]
    [InlineData("USD", null)]
    public void Another_currency_or_rate_is_another_price(string currency, int? rate)
    {
        var (dollars, another) = (new ReceiptPrice(10m, "USD", 35m), new ReceiptPrice(10m, currency, rate));

        var sent = ReceiptLotPrice.Decide(another, clear: false, mayCost: true, own: null, sameLot: false, [dollars]);
        var moved = ReceiptLotPrice.Decide(null, clear: false, mayCost: false, own: another, sameLot: false, [dollars]);

        Assert.Equal(("unitPrice", ReceiptRules.OtherPriceMessage), sent.Refusal);
        Assert.Equal(("lotNo", ReceiptRules.OnePriceMessage), moved.Refusal);
    }

    [Theory]
    [InlineData(10, "USD", 35, null)]
    [InlineData(12, "USD", 35, 3)]
    [InlineData(10, "EUR", 35, 3)]
    [InlineData(10, "USD", 36, 3)]
    [InlineData(10, "USD", null, 3)]
    [InlineData(null, null, null, 3)]
    public void The_first_line_priced_otherwise_than_its_product_and_lot_is_found(int? price, string? currency, int? rate, int? found)
    {
        GoodsReceiptLine[] lines =
        [
            Line(Bearing, "A", 10m, "USD", 35m),
            Line(Bearing, null, 11m, "USD", 35m),
            Line(Guid.NewGuid(), "A", 13m, "USD", 35m),
            Line(Bearing, "A", price, currency, rate),
        ];

        Assert.Equal(found, ReceiptLotPrice.FirstConflict(lines));
    }

    [Fact]
    public void Lines_without_a_lot_are_one_lot_and_no_lines_have_no_conflict()
    {
        Assert.Equal(1, ReceiptLotPrice.FirstConflict([Line(Bearing, null, 10m, "TRY", null), Line(Bearing, null, 12m, "TRY", null)]));
        Assert.Null(ReceiptLotPrice.FirstConflict([]));
    }

    private static ReceiptPrice? Lira(string? price) => price is null or "-" ? null : new ReceiptPrice(int.Parse(price), "TRY", null);

    private static GoodsReceiptLine Line(Guid productId, string? lot, decimal? price, string? currency, decimal? rate) =>
        new() { ProductId = productId, LotNo = lot, UnitPrice = price, Currency = currency, Rate = rate };
}
