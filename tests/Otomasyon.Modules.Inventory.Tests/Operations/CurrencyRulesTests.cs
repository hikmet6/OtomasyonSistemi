using Otomasyon.Modules.Inventory.Operations;

namespace Otomasyon.Modules.Inventory.Tests.Operations;

/// <summary>A line's price: TRY by default, USD or EUR, and a rate only for a foreign currency (issue 11).</summary>
public sealed class CurrencyRulesTests
{
    [Theory]
    [InlineData(null, "TRY")]
    [InlineData(" ", "TRY")]
    [InlineData("try", "TRY")]
    [InlineData(" usd ", "USD")]
    [InlineData("EUR", "EUR")]
    public void The_currency_defaults_to_TRY_and_is_written_in_capitals(string? currency, string expected)
    {
        Assert.Null(CurrencyRules.Check(100m, currency, null));
        Assert.Equal(expected, CurrencyRules.Normalize(currency));
    }

    [Theory]
    [InlineData(100, "GBP", null, "currency")]
    [InlineData(100, "TRY", 1.5, "rate")]
    [InlineData(100, null, 1.5, "rate")]
    [InlineData(100, "USD", 0.0, "rate")]
    [InlineData(100, "USD", -2.0, "rate")]
    [InlineData(100, "USD", 34.1234567, "rate")]
    [InlineData(-1, "TRY", null, "unitPrice")]
    [InlineData(1.23456, "TRY", null, "unitPrice")]
    public void A_wrong_price_names_its_field(double price, string? currency, double? rate, string field)
    {
        Assert.Equal(field, CurrencyRules.Check((decimal)price, currency, (decimal?)rate)?.Field);
    }

    [Fact]
    public void A_foreign_price_takes_a_rate_of_up_to_six_decimals_or_none()
    {
        Assert.Null(CurrencyRules.Check(12.5m, "USD", 34.123456m));
        Assert.Null(CurrencyRules.Check(12.5m, "EUR", null));
        Assert.Null(CurrencyRules.Check(0m, "TRY", null));
        Assert.Equal(["TRY", "USD", "EUR"], CurrencyRules.All);
    }
}
