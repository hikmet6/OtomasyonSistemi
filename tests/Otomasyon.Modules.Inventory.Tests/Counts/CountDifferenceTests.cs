using Otomasyon.Modules.Inventory.Counts;

namespace Otomasyon.Modules.Inventory.Tests.Counts;

/// <summary>
/// The difference of a count (issue 12): per product and storage condition, counted minus system; the counted piles of a
/// key add up, a key the counter did not count counts as zero, a key only the counter found is a surplus.
/// </summary>
public sealed class CountDifferenceTests
{
    private static readonly Guid A = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid C = Guid.Parse("00000000-0000-0000-0000-00000000000c");
    private static readonly Guid Boxed = Guid.Parse("00000000-0000-0000-0000-0000000000b0");
    private static readonly Guid Open = Guid.Parse("00000000-0000-0000-0000-0000000000a0");
    private static readonly Guid Unspecified = Guid.Parse("00000000-0000-0000-0000-0000000000c0");

    private static CountKeyQuantity Q(Guid product, Guid condition, decimal quantity) => new(product, condition, quantity);

    [Fact]
    public void A_shortage_a_surplus_and_an_equal_key()
    {
        var rows = CountDifference.Compute(
            [Q(A, Boxed, 5), Q(B, Boxed, 2), Q(C, Boxed, 4)],
            [Q(A, Boxed, 3), Q(B, Boxed, 3), Q(C, Boxed, 4)]);

        Assert.Equal(-2m, rows.Single(r => r.ProductId == A).Difference);
        Assert.Equal(1m, rows.Single(r => r.ProductId == B).Difference);
        Assert.Equal(0m, rows.Single(r => r.ProductId == C).Difference);
        Assert.Equal([A, B], rows.Where(r => r.Differs).Select(r => r.ProductId));
    }

    [Fact]
    public void A_key_the_counter_did_not_count_is_zero_and_a_key_the_system_does_not_know_is_a_surplus()
    {
        var rows = CountDifference.Compute([Q(A, Boxed, 5)], [Q(B, Boxed, 2)]);

        Assert.Equal((5m, 0m, -5m), rows.Where(r => r.ProductId == A).Select(r => (r.System, r.Counted, r.Difference)).Single());
        Assert.Equal((0m, 2m, 2m), rows.Where(r => r.ProductId == B).Select(r => (r.System, r.Counted, r.Difference)).Single());
    }

    [Fact]
    public void Two_piles_of_the_same_product_are_added_and_so_are_its_balances()
    {
        var rows = CountDifference.Compute([Q(A, Boxed, 2), Q(A, Boxed, 3)], [Q(A, Boxed, 4), Q(A, Boxed, 1)]);

        var row = Assert.Single(rows);
        Assert.Equal((5m, 5m, 0m), (row.System, row.Counted, row.Difference));
        Assert.False(row.Differs);
    }

    [Fact]
    public void The_storage_condition_is_part_of_the_key()
    {
        var rows = CountDifference.Compute([Q(A, Open, 5)], [Q(A, Boxed, 5)]);

        Assert.Equal(5m, rows.Single(r => r.ConditionId == Boxed).Difference);
        Assert.Equal(-5m, rows.Single(r => r.ConditionId == Open).Difference);
    }

    [Fact]
    public void Unspecified_and_boxed_are_two_keys()
    {
        var rows = CountDifference.Compute([Q(A, Unspecified, 3)], [Q(A, Boxed, 3)]);

        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.True(r.Differs));
    }

    [Fact]
    public void Fractions_add_up_exactly()
    {
        var row = Assert.Single(CountDifference.Compute([Q(A, Unspecified, 0.3m)], [Q(A, Unspecified, 0.1m), Q(A, Unspecified, 0.2m)]));

        Assert.Equal(0m, row.Difference);
    }

    [Fact]
    public void An_empty_shelf_counted_empty_has_no_row()
    {
        Assert.Empty(CountDifference.Compute([], []));
        Assert.Empty(CountDifference.Compute([Q(A, Boxed, 0)], []));
    }

    [Fact]
    public void The_rows_follow_the_internal_code_then_the_condition_priority()
    {
        var codes = new Dictionary<Guid, string> { [A] = "RLM-000002", [B] = "RLM-000001", [C] = "RLM-000010" };
        var priorities = new Dictionary<Guid, int> { [Open] = 1, [Boxed] = 6, [Unspecified] = 6 };

        var rows = CountDifference.Compute(
            [Q(C, Boxed, 1), Q(A, Boxed, 1), Q(A, Open, 1)],
            [Q(B, Boxed, 1)],
            codes.GetValueOrDefault,
            id => priorities.GetValueOrDefault(id));

        Assert.Equal([(B, Boxed), (A, Open), (A, Boxed), (C, Boxed)], rows.Select(r => (r.ProductId, r.ConditionId)));
    }
}
