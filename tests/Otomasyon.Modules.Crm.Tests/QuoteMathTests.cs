using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;

namespace Otomasyon.Modules.Crm.Tests;

/// <summary>Every amount of a quote. Decimals come as text: an attribute cannot hold one.</summary>
public sealed class QuoteMathTests
{
    private static decimal N(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    private static decimal? Opt(string? text) => text is null ? null : N(text);

    [Fact]
    public void The_currencies_are_those_of_a_stock_card_in_the_order_of_the_totals() =>
        Assert.Equal(Currencies.All, QuoteMath.Currencies);

    [Fact]
    public void The_largest_quantity_is_that_of_the_stock() => Assert.Equal(StockQuantityRules.Max, QuoteMath.MaxQuantity);

    [Theory]
    [InlineData("100", "10", "90")]
    [InlineData("100", "0", "100")]
    [InlineData("100", "100", "0")]
    [InlineData("0", "35", "0")]
    [InlineData("12.3456", "33.33", "8.2308")]
    [InlineData("0.0001", "50", "0.0001")] // 0.00005: a half goes up
    [InlineData("0.0003", "50", "0.0002")] // 0.00015: not to the even digit below
    [InlineData("0.0005", "50", "0.0003")] // 0.00025: to the even digit it would be 0.0002
    [InlineData("999999999.9999", "0.01", "999899999.9999")]
    public void The_net_price_is_the_list_price_less_the_discount(string list, string discount, string net) =>
        Assert.Equal(N(net), QuoteMath.Net(N(list), N(discount)));

    [Theory]
    [InlineData("100", "90", "10")]
    [InlineData("100", "100", "0")]
    [InlineData("100", "0", "100")]
    [InlineData("3", "2", "33.33")]
    [InlineData("3", "1", "66.67")]
    [InlineData("1000", "999.95", "0.01")] // 0.005: a half goes up
    [InlineData("1000", "999.75", "0.03")] // 0.025: to the even digit it would be 0.02
    [InlineData("0", "0", "0")]
    [InlineData("999999999.9999", "0.0001", "100")]
    public void The_discount_of_a_typed_net_price(string list, string net, string discount) =>
        Assert.Equal(N(discount), QuoteMath.Discount(N(list), N(net)));

    [Theory]
    [InlineData("3", "0.335", "1.01")] // 1.005
    [InlineData("1", "0.005", "0.01")]
    [InlineData("1", "0.0049", "0")]
    [InlineData("0.125", "1", "0.13")] // to the even digit it would be 0.12
    [InlineData("2.0001", "10.5", "21")] // 21.00105
    [InlineData("0.0001", "50", "0.01")] // a quantity of four decimals
    [InlineData("999999999.999", "10", "9999999999.99")]
    public void The_line_amount_is_rounded_half_up_to_two_decimals(string quantity, string net, string amount) =>
        Assert.Equal(N(amount), QuoteMath.LineAmount(N(quantity), N(net)));

    [Theory]
    [InlineData("3", "10.005", "9", "30.02")]
    [InlineData("3", null, "9", "27")]
    [InlineData("0.5", "0.01", "0", "0.01")]
    public void The_line_gross_is_at_the_list_price_or_without_one_at_the_net(string quantity, string? list, string net, string gross) =>
        Assert.Equal(N(gross), QuoteMath.LineGross(N(quantity), Opt(list), N(net)));

    [Theory]
    [InlineData("100", "10", "90", null)] // the discount was typed
    [InlineData("3", "33.33", "2", null)] // the net was typed: 3 less 33.33 % would be 2.0001
    [InlineData("3", "33.33", "2.0001", null)]
    [InlineData("3", "33.33", "2.0002", null)] // the net was typed: it is 33.33 % too
    [InlineData("3", "33.33", "2.001", "discountPercent")]
    [InlineData("100", "10", "91", "discountPercent")]
    [InlineData("100", null, "100", null)]
    [InlineData("100", null, "90", "discountPercent")]
    [InlineData("100", "0", "100.0001", "netPrice")]
    [InlineData("100000", "10", "90004.99", null)] // a percent of two decimals covers 0.01 % of the list price
    [InlineData("100000", "10", "90005", null)] // 9.995: a half goes up
    [InlineData("100000", "10", "90005.01", "discountPercent")]
    [InlineData("100000", "10", "89995.01", null)]
    [InlineData("100000", "10", "89995", "discountPercent")] // 10.005 is 10.01
    [InlineData("100000", null, "99995.01", null)]
    [InlineData("100000", null, "99995", "discountPercent")]
    [InlineData("1000000", "100", "49", null)]
    [InlineData("1000000", "100", "50.01", "discountPercent")]
    [InlineData("999999999.9999", "33.33", "666699999.9999", null)]
    [InlineData("0", "0", "0", null)]
    [InlineData("0", "20", "0", null)]
    [InlineData(null, null, "90", null)]
    [InlineData(null, "10", "90", "discountPercent")]
    [InlineData(null, "0", "90", "discountPercent")]
    [InlineData(null, null, null, null)] // a draft without a price
    [InlineData("100", "10", null, null)]
    [InlineData("100", null, null, null)]
    [InlineData("100", "100.01", null, "discountPercent")]
    [InlineData("100", "-1", null, "discountPercent")]
    [InlineData("100", "10.001", null, "discountPercent")]
    [InlineData("-1", null, null, "listPrice")]
    [InlineData("1.00001", null, null, "listPrice")]
    [InlineData("1000000000", null, null, "listPrice")]
    [InlineData(null, null, "-0.01", "netPrice")]
    [InlineData(null, null, "0.00001", "netPrice")]
    [InlineData(null, null, "1000000000", "netPrice")]
    [InlineData(null, null, "79228162514264337593543950335", "netPrice")]
    public void A_price_holds_when_either_equation_does(string? list, string? discount, string? net, string? field) =>
        Assert.Equal(field, QuoteMath.CheckPrice(Opt(list), Opt(discount), Opt(net))?.Field);

    /// <summary>What is stored for an empty percent, and that the stored triple is taken when it comes back.</summary>
    [Theory]
    [InlineData("100", null, "100", "0")]
    [InlineData("100000", null, "99995.01", "0")]
    [InlineData("0", null, "0", "0")]
    [InlineData("100", null, null, null)]
    [InlineData(null, null, "90", null)]
    [InlineData("3", "33.33", "2", "33.33")]
    [InlineData("100000", "10", "90004.99", "10")]
    [InlineData("0", "20", "0", "20")]
    public void The_stored_discount(string? list, string? discount, string? net, string? stored)
    {
        var found = QuoteMath.StoredDiscount(Opt(list), Opt(discount), Opt(net));

        Assert.Equal(Opt(stored), found);
        Assert.Null(QuoteMath.CheckPrice(Opt(list), found, Opt(net)));
    }

    [Theory]
    [InlineData("999999999.999", null, "999999999.9999", "netPrice")]
    [InlineData("999999999.999", "999999999.9999", "0", "listPrice")]
    [InlineData("999999999.999", "999999999.9999", null, "listPrice")]
    [InlineData("10000000", null, "999999999.9999", null)]
    [InlineData("10000001", null, "999999999.9999", "netPrice")]
    [InlineData("1", null, null, null)]
    public void An_amount_that_does_not_fit_is_named_at_its_price(string quantity, string? list, string? net, string? field) =>
        Assert.Equal(field, QuoteMath.CheckAmount(N(quantity), Opt(list), Opt(net))?.Field);

    [Fact]
    public void Totals_stand_per_currency_and_per_VAT_rate_and_leave_the_alternatives_out()
    {
        var totals = QuoteMath.Totals(
        [
            new(2, 50m, 45m, "EUR", 20m),
            new(3, null, 0.335m, "TRY", 20m),
            new(1, 100m, 90m, "TRY", 10m),
            new(1, 100m, 90m, "TRY", 10.00m, IsAlternative: true),
            new(4, 12.5m, 10m, "TRY", 20.00m),
            new(1, null, 7m, "USD", 0m),
            new(1, null, 999m, "USD", 0m, IsAlternative: true),
            new(9, 10m, null, "USD", 20m), // no price yet: not a part of any total
        ]);

        Assert.Equal(["TRY", "USD", "EUR"], totals.Select(t => t.Currency));
        Assert.Equal((151.01m, 20m, 131.01m, 148.21m), (totals[0].Gross, totals[0].Discount, totals[0].Base, totals[0].Grand));
        Assert.Equal([new QuoteVat(10m, 90m, 9m), new QuoteVat(20m, 41.01m, 8.20m)], totals[0].Vat);
        Assert.Equal((7m, 0m, 7m, 7m), (totals[1].Gross, totals[1].Discount, totals[1].Base, totals[1].Grand));
        Assert.Equal([new QuoteVat(0m, 7m, 0m)], totals[1].Vat);
        Assert.Equal((100m, 10m, 90m, 108m), (totals[2].Gross, totals[2].Discount, totals[2].Base, totals[2].Grand));
    }

    /// <summary>Each line of 0.13 alone would give 0.03 of VAT; the rate is taken of their sum.</summary>
    [Fact]
    public void VAT_is_rounded_once_per_rate_over_the_sum_of_its_lines()
    {
        var total = Assert.Single(QuoteMath.Totals([new(1, null, 0.13m, "TRY", 20m), new(1, null, 0.13m, "TRY", 20m), new(1, null, 0.13m, "TRY", 20m)]));

        Assert.Equal((0.39m, 0.08m, 0.47m), (total.Base, Assert.Single(total.Vat).Amount, total.Grand));
        Assert.Equal(0.03m, Assert.Single(Assert.Single(QuoteMath.Totals([new(1, null, 0.25m, "TRY", 10m)])).Vat).Amount); // 0.025
    }

    [Fact]
    public void Totals_of_nothing_are_nothing() => Assert.Empty(QuoteMath.Totals([]));

    [Fact]
    public void The_largest_quote_still_adds_up_and_says_that_it_does_not_fit()
    {
        var line = new QuoteAmountLine(QuoteMath.MaxQuantity, QuoteMath.MaxPrice, QuoteMath.MaxPrice, "USD", 100m);

        var totals = QuoteMath.Totals(Enumerable.Repeat(line, QuoteLimits.Lines));

        Assert.False(QuoteMath.Fit(totals));
        Assert.NotNull(QuoteMath.TlEquivalent(totals, QuoteMath.MaxRate, null));
        Assert.True(QuoteMath.Fit(QuoteMath.Totals([new(1, null, QuoteMath.MaxPrice, "USD", 100m)])));
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("40", null, null)] // one of the two is missing
    [InlineData(null, "45", null)]
    [InlineData("40.123456", "45.5", "1127.26")] // 100 + 401.63579456 + 625.625
    public void The_equivalent_in_TL_needs_the_rate_of_every_foreign_currency(string? usd, string? eur, string? expected)
    {
        var totals = QuoteMath.Totals([new(1, null, 100m, "TRY", 0m), new(1, null, 10.01m, "USD", 0m), new(1, null, 13.75m, "EUR", 0m)]);

        var found = QuoteMath.TlEquivalent(totals, Opt(usd), Opt(eur));

        Assert.Equal(Opt(expected), found?.Amount);
        if (expected is not null)
        {
            Assert.Equal([new QuoteInfoRate("USD", 40.123456m), new QuoteInfoRate("EUR", 45.5m)], found!.Rates);
        }
    }

    [Fact]
    public void The_equivalent_in_TL_is_rounded_once_and_names_only_the_rates_it_used()
    {
        var dollars = QuoteMath.Totals([new(1, null, 0.01m, "USD", 0m), new(1, null, 1m, "TRY", 0m)]);
        var both = QuoteMath.Totals([new(1, null, 0.01m, "USD", 0m), new(1, null, 0.01m, "EUR", 0m)]);

        Assert.Equal(1.01m, QuoteMath.TlEquivalent(dollars, 0.5m, 45m)!.Amount); // 1.005
        Assert.Equal([new QuoteInfoRate("USD", 0.5m)], QuoteMath.TlEquivalent(dollars, 0.5m, 45m)!.Rates);
        Assert.Equal(0.01m, QuoteMath.TlEquivalent(both, 0.4m, 0.4m)!.Amount); // 0.004 + 0.004; rounded apart it would be 0
        Assert.Null(QuoteMath.TlEquivalent(QuoteMath.Totals([new(1, null, 1m, "TRY", 0m)]), 40m, 45m)); // nothing to convert
    }

    [Theory]
    [InlineData("12.5", "1", "10", "125")]
    [InlineData("125", "10", "1", "12.5")]
    [InlineData("10", "3", "1", "3.3333")]
    public void A_price_in_another_unit_of_the_card(string price, string from, string to, string expected) =>
        Assert.Equal(N(expected), QuoteMath.PerUnit(N(price), N(from), N(to)));

    [Theory]
    [InlineData("0.000001", true)]
    [InlineData("999999", true)]
    [InlineData("0", false)]
    [InlineData("-1", false)]
    [InlineData("999999.000001", false)]
    [InlineData("1.0000001", false)]
    public void A_rate(string rate, bool good) => Assert.Equal(good, QuoteMath.IsRate(N(rate)));
}
