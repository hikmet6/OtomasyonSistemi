using Otomasyon.Modules.Inventory.PutBacks;

namespace Otomasyon.Modules.Inventory.Tests.PutBacks;

/// <summary>T2-09, K6: which part of the goods a document holds came from which shelf.</summary>
public sealed class HeldShelvesTests
{
    private static readonly Guid First = Guid.NewGuid();
    private static readonly Guid Last = Guid.NewGuid();

    private static TakenPart Taken(Guid bin, int hour, decimal quantity) => new(bin, new DateTimeOffset(2026, 12, 1, hour, 0, 0, TimeSpan.Zero), quantity);

    private static (Guid?, decimal)[] Split(decimal held, TakenPart[] taken, params (Guid, decimal)[] returned) =>
        [.. HeldShelves.Split(held, taken, returned).Select(p => (p.BinId, p.Quantity))];

    [Fact]
    public void The_goods_taken_last_are_named_first()
    {
        TakenPart[] taken = [Taken(Last, 12, 3), Taken(First, 9, 2)];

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
        TakenPart[] taken = [Taken(Last, 12, 3), Taken(First, 9, 2)];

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
}
