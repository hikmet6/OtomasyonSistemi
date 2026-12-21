using Otomasyon.Modules.Inventory.Costs;

namespace Otomasyon.Modules.Inventory.Tests.Costs;

/// <summary>Who may write a batch's purchase price and which price stands (T2-01, K10). Pure.</summary>
public sealed class BatchCostRulesTests
{
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    public void An_empty_cost_may_be_filled_with_either_cost_permission(bool mayView, bool mayChange, bool allowed) =>
        Assert.Equal(allowed, BatchCostRules.MayWrite(hasCost: false, mayView, mayChange));

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void A_cost_once_written_is_changed_only_with_the_change_permission(bool mayView, bool mayChange, bool allowed) =>
        Assert.Equal(allowed, BatchCostRules.MayWrite(hasCost: true, mayView, mayChange));

    [Fact]
    public void The_current_cost_is_the_latest_correction_else_the_batch_s()
    {
        Assert.Equal(new BatchCostRules.Cost(12.5m, "USD", 34m, 0), BatchCostRules.Current(12.5m, "USD", 34m, []));
        Assert.Equal(new BatchCostRules.Cost(null, null, null, 0), BatchCostRules.Current(null, null, null, []));
        Assert.Equal(
            new BatchCostRules.Cost(9m, "TRY", null, 3),
            BatchCostRules.Current(12.5m, "USD", 34m, [new BatchCostRules.Cost(10m, "TRY", null, 1), new BatchCostRules.Cost(9m, "TRY", null, 3), new BatchCostRules.Cost(8m, "TRY", null, 2)]));
    }
}
