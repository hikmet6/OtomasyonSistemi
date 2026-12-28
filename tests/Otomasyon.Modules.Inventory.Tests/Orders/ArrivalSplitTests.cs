using Otomasyon.Modules.Inventory.Transfers;

namespace Otomasyon.Modules.Inventory.Tests.Orders;

/// <summary>What of a receipt goes to the order the goods were fetched for (T2-08, K5).</summary>
public sealed class ArrivalSplitTests
{
    private static readonly Guid A = Guid.CreateVersion7();
    private static readonly Guid B = Guid.CreateVersion7();

    private static List<(int, decimal, bool, decimal)> Split((Guid, decimal)[] lines, params (Guid Product, decimal Need)[] needs) =>
        [.. TransferRules.SplitArrival(lines, needs.ToDictionary(n => n.Product, n => n.Need)).Select(p => (p.Line, p.Quantity, p.ForOrder, p.Before))];

    [Fact]
    public void The_order_gets_what_it_needs_and_the_rest_is_free()
    {
        Assert.Equal([(0, 3m, true, 0m)], Split([(A, 3)], (A, 3)));
        Assert.Equal([(0, 2m, true, 0m)], Split([(A, 2)], (A, 3)));
        Assert.Equal([(0, 1m, true, 0m), (0, 2m, false, 1m)], Split([(A, 3)], (A, 1)));
        Assert.Equal([(0, 3m, false, 0m)], Split([(A, 3)], (A, 0)));
        Assert.Equal([(0, 3m, false, 0m), (1, 1m, true, 0m)], Split([(A, 3), (B, 1)], (B, 5)));
    }

    /// <summary>One product in two storage conditions is two lines of the form: the need is met once, over both.</summary>
    [Fact]
    public void A_product_on_two_lines_meets_the_need_once() =>
        Assert.Equal([(0, 2m, true, 0m), (1, 1m, true, 0m), (1, 1m, false, 1m), (2, 4m, false, 0m)], Split([(A, 2), (A, 2), (A, 4)], (A, 3)));

    /// <summary>A quantity the engine refuses reaches it as the form had it.</summary>
    [Fact]
    public void A_wrong_quantity_is_left_as_it_is() => Assert.Equal([(0, 0m, false, 0m), (1, -1m, false, 0m)], Split([(A, 0), (A, -1)], (A, 3)));

    [Fact]
    public void A_transfer_for_nobody_gives_every_line_to_Gelenler() => Assert.Equal([(0, 3m, false, 0m), (1, 1m, false, 0m)], Split([(A, 3), (B, 1)]));
}
