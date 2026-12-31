using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Stock;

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

    /// <summary>The forms and the engine refuse the same rates in the same words, each at its own field; only the forms refuse one on a TRY price.</summary>
    [Theory]
    [InlineData(0.0, false)]
    [InlineData(-2.0, false)]
    [InlineData(34.1234567, false)]
    [InlineData(999_999.5, false)]
    [InlineData(999_999.0, true)]
    [InlineData(34.123456, true)]
    public void The_engine_holds_a_rate_to_the_same_bounds(double rate, bool allowed)
    {
        PostingFailure? Engine(string currency) => MovementRules.CheckShape(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(Guid.NewGuid(), 1, To: new StockTarget(Guid.NewGuid()), Price: new LinePrice(100m, currency, (decimal)rate))]));
        const string message = "Kur sıfırdan büyük, en çok altı ondalıklı bir sayı olmalı.";
        var (form, engine) = (CurrencyRules.Check(100m, "USD", (decimal)rate), Engine("USD"));

        Assert.Equal((allowed ? null : "rate", allowed ? null : message), (form?.Field, form?.Message));
        Assert.Equal((allowed ? null : "lines[0].price", allowed ? null : message), (engine?.Field, engine?.Message));
        Assert.Equal(allowed, Engine("TRY") is null);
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
