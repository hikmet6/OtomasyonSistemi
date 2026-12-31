using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Transfers;

namespace Otomasyon.Modules.Inventory.Tests.Transfers;

/// <summary>The figures of a transfer's product, for its page and for the Excel file (K15, K17, K18).</summary>
public sealed class TransferFiguresTests
{
    [Fact]
    public void Each_kind_of_movement_and_each_area_has_its_own_figure()
    {
        var figures = TransferFigures.Of(
            [
                (MovementKind.TransferDispatch, true, 6), (MovementKind.TransferDispatch, true, 4), (MovementKind.TransferDispatch, false, 3),
                (MovementKind.TransferReceipt, false, 7), (MovementKind.TransferReturn, false, 2), (MovementKind.TransferLoss, false, 1),
            ],
            [(BinKind.Outgoing, 5), (BinKind.InTransit, 2), (BinKind.InTransit, 1)]);

        Assert.Equal(new TransferFigures(InOutgoing: 5, OnTheWay: 3, Sent: 13, Added: 3, Received: 7, Kept: 2, Lost: 1), figures);
    }

    [Fact]
    public void Goods_added_later_were_sent_but_never_picked()
    {
        var figures = TransferFigures.Of([(MovementKind.TransferDispatch, true, 4), (MovementKind.TransferDispatch, false, 3)], [(BinKind.Outgoing, 2)]);

        Assert.Equal((7m, 3m, 6m), (figures.Sent, figures.Added, figures.Picked));
    }

    [Fact]
    public void Nothing_moved_is_nothing_everywhere() => Assert.Equal(new TransferFigures(0, 0, 0, 0, 0, 0, 0), TransferFigures.Of([], []));

    [Theory]
    [InlineData(MovementKind.TransferDispatch, false, true)]
    [InlineData(MovementKind.TransferDispatch, true, false)]
    [InlineData(MovementKind.TransferReceipt, false, false)]
    [InlineData(MovementKind.TransferReturn, false, false)]
    [InlineData(MovementKind.TransferLoss, false, false)]
    public void Only_a_dispatch_that_did_not_leave_Gidecekler_was_added_later(MovementKind kind, bool fromOutgoing, bool added) =>
        Assert.Equal(added, TransferFigures.IsAddedLater(kind, fromOutgoing));

    [Fact]
    public void Products_nobody_asked_for_follow_once_in_the_order_they_first_moved()
    {
        var (asked, first, second) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var day = new DateTimeOffset(2026, 7, 1, 8, 0, 0, TimeSpan.Zero);

        Assert.Equal([first, second], TransferFigures.Unasked(
            [asked], [(second, day.AddHours(2)), (first, day.AddHours(3)), (asked, day), (first, day.AddHours(1))]));
        Assert.Empty(TransferFigures.Unasked([asked], [(asked, day)]));
    }
}
