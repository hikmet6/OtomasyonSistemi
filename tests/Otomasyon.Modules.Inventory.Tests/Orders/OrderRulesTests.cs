using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Orders;

namespace Otomasyon.Modules.Inventory.Tests.Orders;

/// <summary>The order and allocation arithmetic of T2-03 (K7, K10, K11, K15), without a database.</summary>
public sealed class OrderRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 22);

    [Theory]
    [InlineData(5, 0, 5)]
    [InlineData(5, 5, 0)]
    [InlineData(5, 3, 2)]
    [InlineData(2, 3, 0)] // Never below zero, even while a posting is still being checked.
    public void What_is_free_is_the_stock_less_the_allocation(int stock, int allocated, int free) =>
        Assert.Equal(free, OrderRules.Free(stock, allocated));

    [Theory]
    [InlineData(8, 0, 0, 5, 3)]
    [InlineData(8, 2, 3, 0, 3)]
    [InlineData(8, 8, 0, 0, 0)]
    [InlineData(3, 2, 3, 0, 0)] // More set aside than wanted (a return undone): nothing waits.
    public void What_waits_is_wanted_less_delivered_held_and_allocated(int quantity, int delivered, int held, int allocated, int waiting) =>
        Assert.Equal(waiting, OrderRules.Waiting(quantity, delivered, held, allocated));

    [Fact]
    public void A_reservation_line_has_no_quantity_and_nothing_waits() => Assert.Equal(0, OrderRules.Waiting(null, 0, 4, 0));

    [Theory]
    [InlineData(8, 5, 5)]
    [InlineData(3, 5, 3)]
    [InlineData(3, 0, 0)]
    [InlineData(3, -1, 0)]
    public void An_order_takes_what_waits_as_far_as_goods_are_free(int waiting, int free, int allocated) =>
        Assert.Equal(allocated, OrderRules.ToAllocate(waiting, free));

    [Theory]
    // allocated, returned, taken, quantity, delivered, held -> allocated after
    [InlineData(0, 0, 0, 5, 2, 3, 0)] // A delivery from Ayrılanlar allocates nothing.
    [InlineData(0, 2, 0, 5, 0, 3, 2)] // Put back on the shelf without wanting less: allocated again.
    [InlineData(2, 2, 0, 3, 0, 0, 3)] // Never more than is still wanted.
    [InlineData(2, 0, 2, 5, 0, 5, 0)] // The return undone: its goods left the shelf again.
    [InlineData(5, 0, 3, 8, 3, 0, 2)] // Taken from the shelf for the order itself (issue 04): its own allocation is used up, once.
    [InlineData(1, 0, 3, 8, 3, 0, 0)] // Beyond its allocation it takes free goods.
    [InlineData(5, 0, 0, 2, 0, 0, 2)] // The quantity was lowered in the same posting.
    public void A_posting_under_an_order_settles_its_allocation(
        int allocated, int returned, int taken, int quantity, int delivered, int held, int after) =>
        Assert.Equal(after, OrderRules.Settle(allocated, returned, taken, quantity, delivered, held, cancelled: false));

    [Fact]
    public void A_cancelled_order_keeps_no_allocation() =>
        Assert.Equal(0, OrderRules.Settle(allocated: 3, returned: 2, taken: 0, quantity: 5, delivered: 0, held: 0, cancelled: true));

    [Theory]
    [InlineData(8, 2, 3, 3)]
    [InlineData(8, 5, 3, 0)]
    [InlineData(4, 5, 3, 0)] // Lowered since: never below zero.
    public void An_order_still_takes_what_it_wants_less_what_it_got_and_holds(int quantity, int delivered, int held, int takeable) =>
        Assert.Equal(takeable, OrderRules.Takeable(quantity, delivered, held, cancelled: false));

    /// <summary>T2-08, K4: what a bound transfer brings does not wait, is not taken from the shelf and leaves no room for an allocation.</summary>
    [Theory]
    [InlineData(8, 1, 2, 3, 2)]
    [InlineData(8, 0, 0, 8, 0)]
    [InlineData(5, 0, 2, 4, 0)] // Lowered since: never below zero.
    public void What_comes_from_another_location_is_not_asked_for_here_too(int quantity, int delivered, int held, int coming, int left)
    {
        Assert.Equal(left, OrderRules.Waiting(quantity, delivered, held, 0, coming));
        Assert.Equal(left, OrderRules.Takeable(quantity, delivered, held, cancelled: false, coming));
        Assert.Equal(left, OrderRules.Settle(quantity, 0, 0, quantity, delivered, held, cancelled: false, coming));
    }

    /// <summary>T2-09, K1: of the goods an order holds, those it does not want any more go back to a shelf.</summary>
    [Theory]
    [InlineData(5, 0, 5, false, 0)] // all of it wanted
    [InlineData(8, 1, 5, false, 0)] // more wanted than there
    [InlineData(2, 0, 5, false, 3)]
    [InlineData(4, 2, 5, false, 3)]
    [InlineData(2, 2, 3, false, 3)] // got all it wants
    [InlineData(0, 0, 5, false, 5)]
    [InlineData(null, 0, 5, false, 5)] // a product it does not have
    [InlineData(5, 1, 4, true, 4)]
    [InlineData(5, 5, 0, true, 0)]
    public void What_an_order_holds_and_does_not_want_goes_back(int? quantity, int delivered, int held, bool cancelled, int putBack) =>
        Assert.Equal(putBack, OrderRules.PutBack(quantity, delivered, held, cancelled));

    [Fact]
    public void A_reservation_or_a_cancelled_order_takes_nothing_more()
    {
        Assert.Equal(0, OrderRules.Takeable(null, 0, 3, cancelled: false));
        Assert.Equal(0, OrderRules.Takeable(8, 0, 0, cancelled: true));
    }

    [Theory]
    [InlineData(MovementKind.Deliver, BinKind.Shelf, true)] // Delivered from a shelf and undone: the goods are the order's again (T2-04, K18).
    [InlineData(MovementKind.Deliver, BinKind.Incoming, true)]
    [InlineData(MovementKind.Deliver, BinKind.Outgoing, false)] // Back in Gidecekler they are held, not free.
    [InlineData(MovementKind.Sale, BinKind.Shelf, false)]
    [InlineData(null, BinKind.Shelf, false)]
    public void Only_an_undone_delivery_gives_the_order_goods_that_no_area_held(MovementKind? undone, BinKind to, bool gives) =>
        Assert.Equal(gives, OrderRules.UndoneDeliveryReturns(undone, to));

    [Fact]
    public void An_order_closes_when_every_line_is_delivered_and_nothing_is_held()
    {
        Assert.True(OrderClosure.IsClosed(cancelled: false, [new(5, 5, 0), new(2, 3, 0)]));
        Assert.False(OrderClosure.IsClosed(cancelled: false, [new(5, 5, 0), new(2, 1, 0)]));
        Assert.False(OrderClosure.IsClosed(cancelled: false, [new(5, 5, 1)]));
        Assert.False(OrderClosure.IsClosed(cancelled: false, []));
    }

    [Fact]
    public void A_cancelled_order_closes_once_no_goods_are_held()
    {
        Assert.True(OrderClosure.IsClosed(cancelled: true, [new(5, 0, 0)]));
        Assert.False(OrderClosure.IsClosed(cancelled: true, [new(5, 0, 2)]));
        Assert.True(OrderClosure.IsClosed(cancelled: true, []));
    }

    private static AllocationShare Share(string code, OrderPriority priority, DateOnly? delivery, int createdDay, decimal allocated = 2) =>
        new(Guid.NewGuid(), code, priority, delivery, new DateTimeOffset(2026, 12, createdDay, 8, 0, 0, TimeSpan.Zero), allocated);

    [Fact]
    public void Trimming_takes_normal_before_urgent_then_the_furthest_delivery_then_the_newest()
    {
        AllocationShare[] shares =
        [
            Share("urgent", OrderPriority.Urgent, null, 20),
            Share("soon", OrderPriority.Normal, Today, 21),
            Share("later-old", OrderPriority.Normal, Today.AddDays(9), 1),
            Share("later-new", OrderPriority.Normal, Today.AddDays(9), 2),
            Share("undated", OrderPriority.Normal, null, 3),
        ];

        Assert.Equal(["undated", "later-new", "later-old", "soon", "urgent"], AllocationTrim.Order(shares).Select(s => s.Code));
    }

    /// <summary>Two transfers fetch for one order (T2-08): everything else is the same, so the newer one gives way.</summary>
    [Fact]
    public void Trimming_takes_the_newer_of_an_orders_two_transfers_first()
    {
        var older = Share("TR-000001", OrderPriority.Normal, null, 1);
        var newer = older with { Code = "TR-000002" };

        Assert.Equal([newer, older], AllocationTrim.Order([older, newer]));
        Assert.Equal([newer, older], AllocationTrim.Order([newer, older]));
    }

    [Fact]
    public void Trimming_cuts_only_the_shortage()
    {
        AllocationShare[] shares = [Share("old", OrderPriority.Normal, null, 1, 4), Share("new", OrderPriority.Normal, null, 2, 3)];

        var cuts = AllocationTrim.Cut(shares, 5);

        Assert.Equal([("new", 3m, 0m), ("old", 4m, 2m)], cuts.Select(c => (c.Share.Code, c.Share.Allocated, c.Left)));
        Assert.Empty(AllocationTrim.Cut(shares, 0));
    }

    [Theory]
    [InlineData(1, "MS-000001")]
    [InlineData(123456, "MS-123456")]
    [InlineData(1234567, "MS-1234567")]
    public void An_order_is_numbered_in_the_ms_series(long number, string code) => Assert.Equal(code, OrderRules.CodeFor(number));

    [Fact]
    public void A_delivery_date_is_empty_or_within_a_year_from_today()
    {
        Assert.Null(OrderRules.CheckDeliveryDate(null, Today));
        Assert.Null(OrderRules.CheckDeliveryDate(Today, Today));
        Assert.Null(OrderRules.CheckDeliveryDate(Today.AddDays(OrderLimits.MaxDeliveryDays), Today));
        Assert.NotNull(OrderRules.CheckDeliveryDate(Today.AddDays(-1), Today));
        Assert.NotNull(OrderRules.CheckDeliveryDate(Today.AddDays(OrderLimits.MaxDeliveryDays + 1), Today));
    }

    [Fact]
    public void An_order_is_overdue_the_day_after_its_delivery_date()
    {
        Assert.False(OrderRules.IsOverdue(null, Today));
        Assert.False(OrderRules.IsOverdue(Today, Today));
        Assert.True(OrderRules.IsOverdue(Today.AddDays(-1), Today));
    }

    [Fact]
    public void The_stored_numbers_never_change()
    {
        Assert.Equal((1, 2), ((int)CustomerOrderType.Reservation, (int)CustomerOrderType.Order));
        Assert.Equal((1, 2), ((int)OrderPriority.Normal, (int)OrderPriority.Urgent));
        Assert.Equal(
            [("Created", 1), ("LinesAdded", 2), ("QuantityChanged", 3), ("Allocated", 4), ("AllocationReleased", 5), ("AllocationTrimmed", 6),
                ("Converted", 7), ("Cancelled", 8), ("HeaderChanged", 9), ("Reopened", 10), ("Requested", 11), ("Arrived", 12), ("RequestReleased", 13)],
            Enum.GetValues<OrderEventKind>().Select(k => (k.ToString(), (int)k)));
    }
}
