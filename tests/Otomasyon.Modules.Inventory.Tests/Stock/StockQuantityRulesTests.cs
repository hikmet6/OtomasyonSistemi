using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Tests.Stock;

public sealed class StockQuantityRulesTests
{
    [Theory]
    [InlineData("1")]
    [InlineData("0.001")]
    [InlineData("2.35")]
    [InlineData("1.234")]
    [InlineData("999999999.999")]
    public void Accepts_a_positive_quantity_with_at_most_three_decimals(string text) =>
        Assert.Null(StockQuantityRules.Check(decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.2345")]
    [InlineData("0.0001")]
    [InlineData("1000000000")]
    public void Refuses_zero_negative_four_decimals_and_above_the_maximum(string text) =>
        Assert.NotNull(StockQuantityRules.Check(decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void A_box_of_twelve_is_twelve_base_units()
    {
        var (quantity, problem) = StockQuantityRules.ToBase(2m, 12m, baseAllowsFraction: false);

        Assert.Null(problem);
        Assert.Equal(24m, quantity);
    }

    [Fact]
    public void A_whole_unit_refuses_a_fraction()
    {
        var (_, problem) = StockQuantityRules.ToBase(0.5m, 1m, baseAllowsFraction: false);

        Assert.Equal(StockQuantityRules.WholeMessage, problem);
    }

    [Fact]
    public void A_fractional_unit_takes_three_decimals()
    {
        var (quantity, problem) = StockQuantityRules.ToBase(2.35m, 1m, baseAllowsFraction: true);

        Assert.Null(problem);
        Assert.Equal(2.35m, quantity);
    }

    [Fact]
    public void A_conversion_past_three_decimals_is_refused_not_rounded()
    {
        var (_, problem) = StockQuantityRules.ToBase(1.5m, 0.3333m, baseAllowsFraction: true);

        Assert.Equal(StockQuantityRules.ConversionMessage, problem);
    }

    [Fact]
    public void A_conversion_that_ends_whole_passes_a_whole_unit()
    {
        var (quantity, problem) = StockQuantityRules.ToBase(0.5m, 12m, baseAllowsFraction: false);

        Assert.Null(problem);
        Assert.Equal(6m, quantity);
    }
}
