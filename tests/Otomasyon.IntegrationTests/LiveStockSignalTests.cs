using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Stock movements as live signals (issue 17, K3, K8): every posting that commits, a reversal too, sends one Stock signal
/// with its products, shelves, location and movement; a replay of the same key and a refused posting send nothing; the
/// opening import is paced as bulk and ends with a wide signal. Over the real hub, as the administrator's device.
/// </summary>
public sealed class LiveStockSignalTests(LiveHubApiFactory factory) : IClassFixture<LiveHubApiFactory>
{
    private async Task<(StockWorld World, BrowserClient Admin)> WorldAsync(params string[] shelves)
    {
        var admin = await factory.AdministratorAsync();
        return (await StockWorld.CreateAsync(factory, admin.Http, true, shelves), admin);
    }

    [Fact]
    public async Task A_receipt_an_exit_and_a_move_each_send_one_stock_signal_with_their_ids()
    {
        var (world, admin) = await WorldAsync("A-01", "A-02");
        var product = await world.BearingAsync();
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        var receipt = await world.ReceiveAsync(product.Id, "A-01", 5);
        var received = await listener.WaitForAsync(s => s.DocumentId == receipt.MovementId, TimeSpan.FromSeconds(1));
        var exit = await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 1, world.Bin("A-01").Id)]));
        var sold = await listener.WaitForAsync(s => s.DocumentId == exit.MovementId);
        var move = await world.PostedAsync(new PostingRequest(MovementKind.Move,
            [new PostingLine(product.Id, 2, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Bin("A-02").Id))]));
        var moved = await listener.WaitForAsync(s => s.DocumentId == move.MovementId);
        await Task.Delay(LiveListener.Quiet, TestContext.Current.CancellationToken);

        Assert.All([received, sold, moved], signal =>
        {
            Assert.Equal(LiveTopic.Stock, signal.Topic);
            Assert.Equal([product.Id], signal.ProductIds);
            Assert.Equal([world.Branch.Id], signal.BranchIds);
            Assert.False(signal.Wide);
        });
        Assert.Equal([world.Bin("A-01").Id], received.BinIds);
        Assert.Equal(new[] { world.Bin("A-01").Id, world.Bin("A-02").Id }.Order(), moved.BinIds.Order());
        Assert.Equal(3, listener.Received.Count(s => s.Topic == LiveTopic.Stock && s.TouchesProduct(product.Id)));
    }

    [Fact]
    public async Task Goods_taken_over_by_transfer_tell_both_locations_and_the_vehicle_that_left_only_its_own()
    {
        var admin = await factory.AdministratorAsync();
        var route = await TransferRoute.CreateAsync(factory, admin.Http);
        var product = await route.Source.BearingAsync();
        await route.PickedAsync(product.Id, 2, receive: true);
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        var sent = await route.SentAsync(product.Id, 2);
        var left = await listener.WaitForAsync(s => s.DocumentId == sent.MovementId);
        var received = await route.ReceivedAsync(product.Id, 2);
        var arrived = await listener.WaitForAsync(s => s.DocumentId == received.MovementId);

        Assert.Equal((LiveTopic.Stock, LiveTopic.Stock), (left.Topic, arrived.Topic));
        Assert.Equal([route.Source.Branch.Id], left.BranchIds);
        Assert.Equal([route.Source.Branch.Id, route.Target.Branch.Id], arrived.BranchIds);
    }

    [Fact]
    public async Task A_posting_that_cuts_an_allocation_tells_the_order_screens_and_another_does_not()
    {
        var (world, admin) = await WorldAsync("A-01");
        var (held, free) = (await world.BearingAsync(), await world.BearingAsync());
        await world.ReceiveAsync(held.Id, "A-01", 2);
        await world.ReceiveAsync(free.Id, "A-01", 2);
        await world.WriteOrderAsync(held.Id, 2, 2);
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        await world.PostedAsync(new PostingRequest(MovementKind.Waste, [StockWorld.Out(held.Id, 1, world.Bin("A-01").Id)], Reason: "Kırık"));
        var signal = await listener.WaitForAsync(s => s.Topic == LiveTopic.Reservations);
        await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(free.Id, 1, world.Bin("A-01").Id)]));

        Assert.Equal((held.Id, world.Branch.Id), (Assert.Single(signal.ProductIds), Assert.Single(signal.BranchIds)));
        await listener.AssertNoneAsync(s => s.Topic == LiveTopic.Reservations && s.TouchesProduct(free.Id));
    }

    [Fact]
    public async Task A_reversal_sends_its_own_signal()
    {
        var (world, admin) = await WorldAsync("A-01");
        var product = await world.BearingAsync();
        var receipt = await world.ReceiveAsync(product.Id, "A-01", 5);
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        var reversal = await world.ReverseAsync(receipt.MovementId, "Yanlış giriş");

        Assert.True(reversal.Succeeded, reversal.Failure?.Message);
        var signal = await listener.WaitForAsync(s => s.DocumentId == reversal.Posted!.MovementId);
        Assert.Equal([product.Id], signal.ProductIds);
    }

    [Fact]
    public async Task Sending_the_same_key_again_sends_no_second_signal()
    {
        var (world, admin) = await WorldAsync("A-01");
        var product = await world.BearingAsync();
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        var request = new PostingRequest(MovementKind.Receipt,
            [new PostingLine(product.Id, 2, To: new StockTarget(world.Bin("A-01").Id), Batch: world.Bought())], StockOperationTestData.NewKey());

        var first = await world.PostedAsync(request);
        await listener.WaitForAsync(s => s.DocumentId == first.MovementId);
        var again = await world.PostedAsync(request);

        Assert.True(again.AlreadyPosted);
        await listener.AssertNoneAsync(s => s.Topic == LiveTopic.Stock && s.TouchesProduct(product.Id) && s.DocumentId != first.MovementId);
        Assert.Single(listener.Received, s => s.Topic == LiveTopic.Stock && s.TouchesProduct(product.Id));
    }

    [Fact]
    public async Task A_refused_posting_sends_nothing()
    {
        var (world, admin) = await WorldAsync("A-01");
        var product = await world.BearingAsync();
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        var refused = await world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 5, world.Bin("A-01").Id)]));

        Assert.False(refused.Succeeded);
        await listener.AssertNoneAsync(s => s.Topic == LiveTopic.Stock && s.TouchesProduct(product.Id));
    }

    [Fact]
    public async Task The_opening_import_sends_fewer_messages_than_parts_ends_wide_and_drops_no_card()
    {
        var (world, admin) = await WorldAsync("A-01");
        var second = await InventoryTestData.CreateBranchAsync(world.Admin, "S" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant());
        var third = await InventoryTestData.CreateBranchAsync(world.Admin, "S" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant());
        var cards = new[] { await world.BearingAsync(), await world.BearingAsync(), await world.BearingAsync() };
        string[] headers = ["Marka", "Kategori", "Ana kod", "Tam kod", "Miktar", "Birim", "Muhafaza durumu", "Raf kodu", "Lokasyon kodu", "Giriş tarihi"];
        string[] Row(ProductSummary card, string location) =>
            [world.Brand.Name, world.Bearings.CodePrefix, "", card.Designation, "2", world.Piece.Name, "", "B-01", location, ""];
        var file = ExcelTestData.Xlsx(headers, Row(cards[0], world.Branch.Code), Row(cards[1], second.Code), Row(cards[2], third.Code));
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        var report = await world.Admin.ImportAsync("acilis-stogu", file);

        Assert.True(report.Created == 3, report.Describe());
        var last = await listener.WaitForAsync(s => s.Topic == LiveTopic.Stock && s.Wide);
        await Task.Delay(LiveListener.Quiet, TestContext.Current.CancellationToken);
        var stock = listener.Received.Where(s => s.Topic == LiveTopic.Stock).ToList();
        Assert.InRange(stock.Count, 1, 2);
        Assert.Same(last, stock[^1]);
        // No card lost: the closing wide signal names the location of every posted card, so each card's screens read again
        // (review 17 engine M-5; a check on TouchesProduct would pass through the wide signal whatever was posted).
        Assert.Equal(new[] { world.Branch.Id, second.Id, third.Id }.Order(), last.BranchIds.Order());
        Assert.All(new[] { world.Branch.Id, second.Id, third.Id }, location => Assert.True(last.TouchesBranch(location)));
        Assert.All(stock.SkipLast(1), s => Assert.All(s.ProductIds, id => Assert.Contains(id, cards.Select(c => c.Id))));
    }
}
