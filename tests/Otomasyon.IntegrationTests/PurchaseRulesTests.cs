using Otomasyon.Modules.Reporting.Purchasing;

namespace Otomasyon.IntegrationTests;

/// <summary>The arithmetic of Alım Önerisi (T2-12), without a database.</summary>
public sealed class PurchaseRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 30);

    [Theory]
    [InlineData(30, 0, 1)]
    [InlineData(30, 2, 3)]
    [InlineData(30, 28, 29)]
    [InlineData(30, 29, 30)]
    [InlineData(30, 30, 30)]
    [InlineData(90, 40, 41)]
    [InlineData(90, 88, 89)]
    [InlineData(90, 89, 90)]
    [InlineData(90, 400, 90)]
    [InlineData(365, 40, 41)]
    [InlineData(365, 364, 365)]
    [InlineData(365, 400, 365)]
    // A clock that was wrong for a while: no history is not a negative one.
    [InlineData(90, -3, 0)]
    public void Data_days_count_both_ends_and_stop_at_the_period(int period, int firstSaleDaysAgo, int expected) =>
        Assert.Equal(expected, PurchaseRules.DataDays(period, Today.AddDays(-firstSaleDaysAgo), Today));

    [Fact]
    public void Without_a_sale_there_are_no_data_days() => Assert.Equal(0, PurchaseRules.DataDays(90, null, Today));

    [Theory]
    [InlineData(0, 12)]
    [InlineData(1, 12)]
    [InlineData(3, 12)]
    [InlineData(29, 12)]
    [InlineData(30, 12)]
    [InlineData(40, 9)]
    [InlineData(90, 4)]
    public void A_history_shorter_than_thirty_days_is_divided_by_thirty(int dataDays, int monthly)
    {
        Assert.Equal(monthly, PurchaseRules.Monthly(12, dataDays));
        Assert.Equal(monthly * 2, PurchaseRules.Suggestion(12, dataDays, 2, 0, 0, allowsFraction: false));
    }

    [Theory]
    [InlineData(75.1, 90, 25.033)]
    [InlineData(1575.1, 101, 467.851)]
    [InlineData(0.0005, 30, 0.001)]
    public void A_monthly_average_is_told_in_three_decimals(decimal sales, int dataDays, decimal expected) =>
        Assert.Equal(expected, PurchaseRules.Monthly(sales, dataDays));

    [Theory]
    [InlineData(90, 30, 0, 90, 0)]
    [InlineData(90, 30, 0, 500, 0)]
    [InlineData(90, 30, 5, 500, 0)]
    [InlineData(90, 30, 5, 94.5, 1)]
    [InlineData(0, 0, 5, 0, 5)]
    [InlineData(0, 0, 0, 0, 0)]
    public void The_suggestion_is_never_negative(decimal sales, int dataDays, decimal waiting, decimal onHand, decimal expected) =>
        Assert.Equal(expected, PurchaseRules.Suggestion(sales, dataDays, 1, waiting, onHand, allowsFraction: false));

    [Theory]
    [InlineData(82, 41, 2, 5, 68, 57)]
    [InlineData(82, 41, 2, 0, 0, 120)]
    [InlineData(7, 90, 9, 0, 0, 21)]
    [InlineData(1, 90, 3, 0, 0, 1)]
    [InlineData(1, 90, 1, 0, 0, 1)]
    [InlineData(100, 90, 3, 0, 0, 100)]
    [InlineData(100, 90, 1, 0, 33, 1)]
    [InlineData(100, 90, 1, 0, 33.333, 1)]
    // Worked out from an average that was rounded first (33.333), this one would be one short or one too many.
    [InlineData(100, 90, 6, 0, 0, 200)]
    [InlineData(101, 90, 6, 0, 0, 202)]
    [InlineData(1000, 90, 12, 0, 0, 4000)]
    public void A_whole_unit_rounds_up_to_a_whole_number_and_an_exact_number_stays(
        decimal sales, int dataDays, int target, decimal waiting, decimal onHand, decimal expected) =>
        Assert.Equal(expected, PurchaseRules.Suggestion(sales, dataDays, target, waiting, onHand, allowsFraction: false));

    [Theory]
    [InlineData(75.1, 90, 4, 0, 10.25, 89.884)]
    [InlineData(100, 90, 1, 0, 0, 33.334)]
    // Worked out from the average that is shown (33.333), this one would be 199.998.
    [InlineData(100, 90, 6, 0, 0, 200)]
    [InlineData(12.5, 30, 1, 0.125, 0, 12.625)]
    [InlineData(0.001, 90, 1, 0, 0, 0.001)]
    public void A_fraction_unit_rounds_up_to_three_decimals(decimal sales, int dataDays, int target, decimal waiting, decimal onHand, decimal expected) =>
        Assert.Equal(expected, PurchaseRules.Suggestion(sales, dataDays, target, waiting, onHand, allowsFraction: true));

    [Fact]
    public void The_target_months_zero_leave_only_the_waiting_orders() =>
        Assert.Equal(4, PurchaseRules.Suggestion(500, 90, 0, 7, 3, allowsFraction: false));

    [Fact]
    public void The_largest_target_of_the_active_cards_wins()
    {
        var (root, child, none, zero) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var categories = new Dictionary<Guid, (Guid? ParentId, int? Own)>
        {
            [root] = (null, 5), [child] = (root, null), [none] = (null, null), [zero] = (null, 0),
        };
        int Target(params (Guid CategoryId, bool IsActive)[] cards) => PurchaseRules.TargetMonths(cards, categories);

        Assert.Equal(5, Target((none, true), (child, true)));
        Assert.Equal(5, Target((child, true), (none, true)));
        Assert.Equal(3, Target((none, true), (child, false)));
        Assert.Equal(3, Target((zero, true), (none, true)));
        Assert.Equal(0, Target((zero, true), (child, false)));
    }
}
