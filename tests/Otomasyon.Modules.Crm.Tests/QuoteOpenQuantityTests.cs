using Otomasyon.Modules.Crm.Contracts;

namespace Otomasyon.Modules.Crm.Tests;

public sealed class QuoteOpenQuantityTests
{
    private static readonly Guid Main = Guid.NewGuid();
    private static readonly Guid Alternative = Guid.NewGuid();
    private static readonly Guid Second = Guid.NewGuid();

    private static readonly QuoteLineQuantity[] Lines = [new(Main, null, 10m), new(Alternative, Main, 10m), new(Second, null, 2.5m)];

    [Fact]
    public void Without_orders_every_main_line_is_open_and_an_alternative_is_no_line_of_its_own()
    {
        var open = QuoteOpenQuantities.Of(Lines, []);

        Assert.Equal(new Dictionary<Guid, decimal> { [Main] = 10m, [Second] = 2.5m }, open);
    }

    [Fact]
    public void An_order_of_any_member_takes_from_its_group()
    {
        var open = QuoteOpenQuantities.Of(Lines, [new(Main, 3m), new(Alternative, 4m), new(Second, 2.5m)]);

        Assert.Equal(new Dictionary<Guid, decimal> { [Main] = 3m, [Second] = 0m }, open);
    }

    [Fact]
    public void More_ordered_than_quoted_leaves_nothing_open_and_a_line_of_another_revision_counts_for_nothing() =>
        Assert.Equal(new Dictionary<Guid, decimal> { [Main] = 0m, [Second] = 2.5m }, QuoteOpenQuantities.Of(Lines, [new(Alternative, 11m), new(Guid.NewGuid(), 1m)]));
}
