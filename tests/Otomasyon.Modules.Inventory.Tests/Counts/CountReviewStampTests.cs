using Otomasyon.Modules.Inventory.Counts;

namespace Otomasyon.Modules.Inventory.Tests.Counts;

/// <summary>The review stamp (issue 12): the same totals give the same stamp in any order; any changed total gives another.</summary>
public sealed class CountReviewStampTests
{
    private static readonly Guid A = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid Boxed = Guid.Parse("00000000-0000-0000-0000-0000000000b0");
    private static readonly Guid Open = Guid.Parse("00000000-0000-0000-0000-0000000000a0");

    private static CountKeyQuantity Q(Guid product, Guid condition, decimal quantity) => new(product, condition, quantity);

    [Fact]
    public void The_order_of_the_rows_and_trailing_zeros_do_not_change_the_stamp()
    {
        var one = CountReviewStamp.Compute([Q(A, Boxed, 2), Q(B, Open, 1), Q(A, Boxed, 3)], [Q(A, Boxed, 5.000m)]);
        var other = CountReviewStamp.Compute([Q(B, Open, 1.0m), Q(A, Boxed, 5)], [Q(A, Boxed, 4), Q(A, Boxed, 1)]);

        Assert.Equal(one, other);
        Assert.False(string.IsNullOrWhiteSpace(one));
    }

    [Fact]
    public void A_changed_system_or_counted_total_changes_the_stamp()
    {
        var stamp = CountReviewStamp.Compute([Q(A, Boxed, 5)], [Q(A, Boxed, 4)]);

        Assert.NotEqual(stamp, CountReviewStamp.Compute([Q(A, Boxed, 6)], [Q(A, Boxed, 4)]));
        Assert.NotEqual(stamp, CountReviewStamp.Compute([Q(A, Boxed, 5)], [Q(A, Boxed, 3)]));
        Assert.NotEqual(stamp, CountReviewStamp.Compute([Q(A, Open, 5)], [Q(A, Boxed, 4)]));
        Assert.NotEqual(stamp, CountReviewStamp.Compute([Q(A, Boxed, 5)], [Q(A, Boxed, 4), Q(B, Boxed, 1)]));
        Assert.NotEqual(CountReviewStamp.Compute([Q(A, Boxed, 5)], []), CountReviewStamp.Compute([], [Q(A, Boxed, 5)]));
    }
}
