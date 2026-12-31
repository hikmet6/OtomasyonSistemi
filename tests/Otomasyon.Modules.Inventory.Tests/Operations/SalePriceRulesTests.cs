using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;

namespace Otomasyon.Modules.Inventory.Tests.Operations;

/// <summary>Who may write a sale price, which one stands and how it reads per base unit (T2-04, K16, K25, K26). Pure.</summary>
public sealed class SalePriceRulesTests
{
    [Theory]
    [InlineData(false, true, false, true)]
    [InlineData(false, true, true, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, true, true, true)]
    [InlineData(false, false, true, false)] // Changing needs seeing too.
    [InlineData(true, false, true, false)]
    [InlineData(false, false, false, false)]
    public void An_empty_price_is_filled_by_who_sees_prices_and_a_written_one_changed_by_who_may(bool hasPrice, bool mayView, bool mayChange, bool allowed) =>
        Assert.Equal(allowed, SalePriceRules.MayWrite(hasPrice, mayView, mayChange));

    [Theory]
    [InlineData(100, 12, "8.33333333")]
    [InlineData(100, 1, "100")]
    [InlineData(1, 8, "0.125")]
    [InlineData(1, 32, "0.03125")]
    [InlineData(1, 512000, "0.00000195")] // 0.000001953125
    [InlineData(1, 64000000, "0.00000002")] // 0.000000015625: away from zero.
    [InlineData(0, 12, "0")]
    public void A_price_per_entered_unit_becomes_a_price_per_base_unit(int price, int factor, string expected) =>
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), SalePriceRules.ToBase(price, factor));

    /// <summary>What the reports count before and after a correction that keeps the price that stands (1.000 boxes, belts in mm).</summary>
    [Theory]
    [InlineData("100", 12, 12_000, true)] // 99.999,99996 is 100.000,0000 to four decimals
    [InlineData("9.99", 7, 7_000, true)]
    [InlineData("100", 30_000, 30_000_000, false)] // 99.999,90
    [InlineData("0.0125", 1, 7, true)]
    [InlineData("0", 12, 12_000, true)]
    [InlineData("999999999", 1, 999_999_999, true)]
    public void A_correction_with_the_same_price_keeps_the_amount_or_is_known_not_to(string price, int factor, int quantity, bool keeps)
    {
        var line = new SaleLinePrice(decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture), "USD", null, factor, quantity);

        Assert.Equal(keeps, SalePriceRules.KeepsAmount([line], SalePriceRules.Current([line], []).UnitPrice!.Value));
    }

    /// <summary>A piece typed with four decimals beside its box: few of them come to the same kuruş, many do not.</summary>
    [Theory]
    [InlineData(6, true)]
    [InlineData(140, false)] // 1.166,662 and 1.166,66667
    public void Lines_in_two_units_keep_their_amount_only_to_the_kurus(int pieces, bool keeps)
    {
        SaleLinePrice[] lines = [new(100, "USD", null, 12, 12), new(8.3333m, "USD", null, 1, pieces)];

        Assert.Equal(keeps, SalePriceRules.KeepsAmount(lines, SalePriceRules.Current(lines, []).UnitPrice!.Value));
    }

    [Fact]
    public void An_amount_too_large_to_work_out_is_not_said_to_stay() =>
        Assert.False(SalePriceRules.KeepsAmount([new(99_999_999_999_999m, "USD", null, 0.000001m, 999_999_999_999_999m)], 99_999_999_999_999m));

    [Fact]
    public void Only_a_sale_and_a_delivery_have_a_price_to_correct()
    {
        Assert.Equal([MovementKind.Sale, MovementKind.Deliver], Enum.GetValues<MovementKind>().Where(SalePriceRules.Corrects));
        Assert.All(Enum.GetValues<MovementKind>().Where(SalePriceRules.Corrects), k => Assert.True(MovementTexts.PriceIsSale(k)));
    }

    [Fact]
    public void The_current_price_is_the_latest_correction_else_the_one_the_lines_agree_on()
    {
        SaleLinePrice[] same = [new(100, "TRY", null, 12, 12), new(100, "TRY", null, 12, 12)];
        SaleLinePrice[] mixed = [new(100, "TRY", null, 1, 1), new(90, "TRY", null, 1, 1)];
        SaleLinePrice[] sameInBase = [new(24, "TRY", null, 12, 12), new(2, "TRY", null, 1, 1)];

        Assert.Equal(new SalePrice(8.33333333m, "TRY", null, 0), SalePriceRules.Current(same, []));
        Assert.Equal(new SalePrice(2, "TRY", null, 0), SalePriceRules.Current(sameInBase, []));
        Assert.Equal(new SalePrice(null, null, null, 0), SalePriceRules.Current(mixed, []));
        Assert.Equal(new SalePrice(null, null, null, 0), SalePriceRules.Current([new(null, null, null, 1, 1)], []));
        Assert.Equal(new SalePrice(7, "USD", 41, 2), SalePriceRules.Current(mixed, [new(9, "TRY", null, 1), new(7, "USD", 41, 2)]));
    }

    /// <summary>A price is typed with four decimals, so one agreed per box cannot be typed exactly per piece: the two are the same price.</summary>
    [Fact]
    public void Lines_in_two_units_agree_when_their_prices_are_the_same_as_typed()
    {
        SalePrice exact = new(8.33333333m, "TRY", null, 0), none = new(null, null, null, 0);

        Assert.Equal(exact, SalePriceRules.Current([new(8.3333m, "TRY", null, 1, 1), new(100, "TRY", null, 12, 12), new(41.6667m, "TRY", null, 5, 5)], []));
        Assert.Equal(none, SalePriceRules.Current([new(8.3334m, "TRY", null, 1, 1), new(100, "TRY", null, 12, 12)], []));
        Assert.Equal(none, SalePriceRules.Current([new(8.3333m, "USD", null, 1, 1), new(100, "TRY", null, 12, 12)], []));
        Assert.Equal(none, SalePriceRules.Current([new(null, null, null, 1, 1), new(100, "TRY", null, 12, 12)], []));
        Assert.Equal(none, SalePriceRules.Current([new(8.3333m, "TRY", null, 1, 1), new(null, null, null, 12, 12)], []));
        Assert.Equal(none, SalePriceRules.Current([new(1.25m, "TRY", null, 1000, 1000), new(1.26m, "TRY", null, 1000, 1000)], [])); // both 0,0013 a millimetre
    }

    /// <summary>
    /// A small unit sold in large numbers does not get another unit's price: no line may lose or gain half a kuruş by it, or a
    /// slip would show a price the reports do not count with.
    /// </summary>
    [Theory]
    [InlineData("100", "12", "8.3333", "6", true)]
    [InlineData("100", "12", "8.3333", "149", true)]
    [InlineData("100", "12", "8.3333", "151", false)]
    [InlineData("100", "12", "8.3333", "100000", false)]
    [InlineData("1.349", "1000", "0.0013", "100000", false)]
    [InlineData("1.25", "1000", "0.0013", "10", true)]
    [InlineData("24", "12", "2", "1000000000", true)]
    public void A_large_quantity_in_a_small_unit_agrees_only_at_its_own_money(string price, string factor, string small, string quantity, bool agrees)
    {
        static decimal Number(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        var (perLarge, large) = (Number(price), Number(factor));

        var stands = SalePriceRules.Current([new(perLarge, "TRY", null, large, large), new(Number(small), "TRY", null, 1, Number(quantity))], []);

        Assert.Equal(agrees ? new SalePrice(SalePriceRules.ToBase(perLarge, large), "TRY", null, 0) : new SalePrice(null, null, null, 0), stands);
    }

    /// <summary>What a window read and sends back is the price that stands; any other price is a new one.</summary>
    [Theory]
    [InlineData("8.33333333", "1", "8.33333333")]
    [InlineData("41.6667", "5", "8.33333333")]
    [InlineData("8.3333", "1", "8.3333")]
    [InlineData("0.00833333", "0.001", "8.33333333")]
    [InlineData("0.0083", "0.001", "8.3")]
    [InlineData("120", "12", "10")]
    public void A_price_sent_as_it_reads_stays_what_it_was(string sent, string factor, string expected)
    {
        static decimal Number(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(Number(expected), SalePriceRules.ToBase(Number(sent), Number(factor), 8.33333333m));
    }

    [Fact]
    public void Lines_sold_at_two_prices_have_a_price_although_none_is_the_current_one()
    {
        Assert.True(SalePriceRules.HasPrice([new(100, "TRY", null, 1, 1), new(90, "TRY", null, 1, 1)], []));
        Assert.True(SalePriceRules.HasPrice([new(100, "TRY", null, 1, 1), new(null, null, null, 1, 1)], []));
        Assert.False(SalePriceRules.HasPrice([new(null, null, null, 1, 1)], []));
        Assert.True(SalePriceRules.HasPrice([new(null, null, null, 1, 1)], [new(0, "TRY", null, 1)]));
        Assert.True(SalePriceRules.HasPrice([new(0, "TRY", null, 1, 1)], [])); // Given away is a price.
    }

    [Fact]
    public void A_price_of_a_document_is_overwritten_when_another_one_is_written_over_it()
    {
        Assert.False(SalePriceRules.Overwrites(new(null, null, null, 0), new(5, "TRY", null, 0)));
        Assert.False(SalePriceRules.Overwrites(new(5, "TRY", null, 0), new(5.0000m, "TRY", null, 0)));
        Assert.True(SalePriceRules.Overwrites(new(5, "TRY", null, 0), new(6, "TRY", null, 0)));
        Assert.True(SalePriceRules.Overwrites(new(5, "TRY", null, 0), new(5, "USD", null, 0)));
        Assert.True(SalePriceRules.Overwrites(new(5, "USD", 40, 0), new(5, "USD", 41, 0)));
        Assert.True(SalePriceRules.Overwrites(new(5, "TRY", null, 0), new(null, null, null, 0)));
    }

    [Theory]
    [InlineData(1, "TF-000001")]
    [InlineData(1234567, "TF-1234567")]
    public void A_slip_is_numbered_in_the_tf_series(long number, string code) => Assert.Equal(code, DeliveryNoteRules.CodeFor(number));

    [Fact]
    public void Teslim_alan_is_trimmed_and_an_empty_one_is_none()
    {
        Assert.Null(DeliveryNoteRules.ReceivedBy("  "));
        Assert.Equal("Ahmet Usta", DeliveryNoteRules.ReceivedBy(" Ahmet Usta "));
        Assert.Null(DeliveryNoteRules.CheckReceivedBy(new string('a', 100)));
        Assert.Null(DeliveryNoteRules.CheckReceivedBy(" " + new string('a', 100) + " "));
        Assert.NotNull(DeliveryNoteRules.CheckReceivedBy(new string('a', 101)));
    }
}
