using Otomasyon.Modules.Inventory.PutBacks;

namespace Otomasyon.Modules.Inventory.Tests.PutBacks;

/// <summary>T2-09, K6: which part of the goods a document holds came from which shelf.</summary>
public sealed class HeldShelvesTests
{
    private static readonly Guid First = Guid.NewGuid();
    private static readonly Guid Last = Guid.NewGuid();

    private static ShelfMove Taken(Guid bin, int hour, decimal quantity) => new(bin, new DateTimeOffset(2026, 12, 1, hour, 0, 0, TimeSpan.Zero), quantity, false);

    private static ShelfMove Back(Guid bin, int hour, decimal quantity) => Taken(bin, hour, quantity) with { IsReturn = true };

    private static (Guid?, decimal)[] Walk(decimal held, params ShelfMove[] moves) =>
        [.. HeldShelves.Split(held, moves.OrderBy(m => m.At)).Select(p => (p.BinId, p.Quantity))];

    /// <summary>What went back after everything was taken.</summary>
    private static (Guid?, decimal)[] Split(decimal held, ShelfMove[] taken, params (Guid Bin, decimal Quantity)[] returned) =>
        Walk(held, [.. taken, .. returned.Select(r => Back(r.Bin, 20, r.Quantity))]);

    [Fact]
    public void The_goods_taken_last_are_named_first()
    {
        ShelfMove[] taken = [Taken(Last, 12, 3), Taken(First, 9, 2)];

        Assert.Equal([(Last, 3m), (First, 2m)], Split(5, taken));
        // Some of it was delivered.
        Assert.Equal([(Last, 3m), (First, 1m)], Split(4, taken));
        Assert.Equal([(Last, 2m)], Split(2, taken));
        Assert.Empty(Split(0, taken));
    }

    [Fact]
    public void A_shelf_goods_were_taken_from_twice_is_one_row()
    {
        Assert.Equal([(Last, 4m), (First, 2m)], Split(6, [Taken(Last, 12, 3), Taken(First, 11, 2), Taken(Last, 9, 1)]));
    }

    [Fact]
    public void What_went_back_is_off_the_shelf_it_went_to_and_what_went_elsewhere_off_the_last_ones()
    {
        ShelfMove[] taken = [Taken(Last, 12, 3), Taken(First, 9, 2)];

        Assert.Equal([(Last, 3m)], Split(3, taken, (First, 2)));
        Assert.Equal([(First, 2m)], Split(2, taken, (Last, 3)));
        Assert.Equal([(First, 1m)], Split(1, taken, (Guid.NewGuid(), 1), (Guid.NewGuid(), 3)));

        // More went to a shelf than came from it.
        Assert.Equal([(Last, 1m)], Split(1, taken, (First, 4)));
    }

    [Fact]
    public void Goods_that_were_picked_nowhere_here_name_no_shelf()
    {
        Assert.Equal([(null, 3m)], Split(3, []));
        Assert.Equal([(Last, 2m), (null, 1m)], Split(3, [Taken(Last, 12, 2)]));
    }

    [Fact]
    public void What_went_back_is_off_what_was_taken_before_it_only()
    {
        // From one shelf, put on another and taken again from there.
        Assert.Equal([(Last, 5m)], Walk(5, Taken(First, 9, 5), Back(Last, 10, 5), Taken(Last, 11, 5)));
        // Only a part went back meanwhile.
        Assert.Equal([(Last, 2m), (First, 3m)], Walk(5, Taken(First, 9, 5), Back(Last, 10, 2), Taken(Last, 11, 2)));
        // Back where it came from and taken once more.
        Assert.Equal([(First, 5m)], Walk(5, Taken(First, 9, 5), Back(First, 10, 5), Taken(First, 11, 5)));
        // What was put back before is off the shelf that was last then, not off the one taken from since.
        var other = Guid.NewGuid();
        Assert.Equal([(other, 4m), (First, 2m)], Walk(6, Taken(First, 8, 2), Taken(Last, 9, 3), Back(Guid.NewGuid(), 10, 3), Taken(other, 11, 4)));
    }
}
