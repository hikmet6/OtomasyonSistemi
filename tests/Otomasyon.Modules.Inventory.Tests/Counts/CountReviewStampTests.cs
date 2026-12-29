using Otomasyon.Modules.Inventory.Contracts;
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

    /// <summary>T2-10: the database gives the goods in documents and the movements in any order.</summary>
    [Fact]
    public void The_order_of_what_stands_beside_the_differences_does_not_change_the_stamp()
    {
        DocumentGoods[] goods =
        [
            new(new DocumentRef(DocumentKind.GoodsReceipt, B), "MK-000001", CountDocumentState.AwaitingControl, A, 5),
            new(new DocumentRef(DocumentKind.GoodsReceipt, A), "MK-000002", CountDocumentState.HeldInDamaged, B, 2.50m),
            new(new DocumentRef(DocumentKind.Transfer, A), "TR-000001", CountDocumentState.ComingHere, A, 1),
        ];
        MovedGoods[] moved =
        [
            new(B, MovementKind.Sale, default, DocumentRef.None, null, A, false, 1),
            new(A, MovementKind.Receipt, default, DocumentRef.None, null, B, true, 3),
        ];
        var stamp = CountReviewStamp.Covering("S", goods, moved);

        Assert.Equal(stamp, CountReviewStamp.Covering("S", [goods[2], goods[1] with { Quantity = 2.5m }, goods[0]], [moved[1], moved[0]]));
        Assert.NotEqual(stamp, CountReviewStamp.Covering("S", goods[1..], moved));
        Assert.NotEqual(stamp, CountReviewStamp.Covering("S", goods, moved[1..]));
        Assert.NotEqual(stamp, CountReviewStamp.Covering("T", goods, moved));
    }
}
