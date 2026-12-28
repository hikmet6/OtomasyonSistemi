using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-02 wired into the rest (step 6): a goods receipt's Raflandı (K7) on its detail and list, the movement history naming
/// a shelving by its list's <c>RL-</c> code and linking to it, and the movement history filtered by that code.
/// </summary>
public sealed class PutawayWiringTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<ReceiptRow> RowAsync(HttpClient client, StockWorld world, Guid receiptId) =>
        (await client.GetFromJsonAsync<ReceiptList>($"/api/receipts?branchId={world.Branch.Id}&state=all", Ct))!.Items.Single(r => r.Id == receiptId);

    [Fact]
    public async Task A_receipt_waits_for_shelving_after_its_control_and_reads_raflandi_once_its_list_shelved_it_all()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var opened = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(bearing.Id, 3, 3, 0));
        var before = await world.Admin.ReceiptAsync(opened.Id);

        var controlled = await world.Admin.ControlledAsync(opened);
        var waiting = await world.Admin.ReceiptAsync(controlled.Id);
        var waitingRow = await RowAsync(world.Admin, world, controlled.Id);
        var source = new DocumentRef(DocumentKind.GoodsReceipt, controlled.Id);
        var list = await world.Admin.OpenedAsync(PutawayTestData.Open(world) with { SourceDocument = source });
        await world.Admin.ShelvedAsync(list.Header.Id, list.Lines[0].Id, world.Bin("AA01").Id, 3);
        var shelved = await world.Admin.ReceiptAsync(controlled.Id);
        var shelvedRow = await RowAsync(world.Admin, world, controlled.Id);

        Assert.Equal(ShelvingState.NothingToShelve, before.Shelving);
        Assert.Equal((ShelvingState.Waiting, ShelvingState.Waiting), (waiting.Shelving, waitingRow.Shelving));
        Assert.Equal((3m, 3m), (list.Lines[0].Planned, list.Lines[0].InIncoming));
        Assert.Equal((ShelvingState.Shelved, ShelvingState.Shelved), (shelved.Shelving, shelvedRow.Shelving));
    }

    [Fact]
    public async Task Excess_released_into_Gelenler_later_makes_a_shelved_receipt_wait_again()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var receipt = await world.Admin.ControlledAsync(await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(bearing.Id, 3, 5, 0)));
        var list = await world.Admin.OpenedAsync(PutawayTestData.Open(world) with { SourceDocument = new DocumentRef(DocumentKind.GoodsReceipt, receipt.Id) });
        await world.Admin.ShelvedAsync(list.Header.Id, list.Lines[0].Id, world.Bin("AA01").Id, 3);
        var shelved = await world.Admin.ReceiptAsync(receipt.Id);

        var released = await world.Admin.DecidedAsync(receipt.Id, receipt.Of(DiscrepancyType.Excess), DiscrepancyDecision.Accept);

        Assert.Equal((ShelvingState.Shelved, ShelvingState.Waiting), (shelved.Shelving, released.Shelving));
    }

    /// <summary>T2-06: a transfer keeps the batch, so goods that come back lie in Gelenler under their old receipt, which waits until they are shelved.</summary>
    [Fact]
    public async Task Goods_that_come_back_by_a_transfer_make_their_old_receipt_wait_again_until_they_are_shelved()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var (home, away, admin) = (route.Source, route.Target, route.Source.Admin);
        var bearing = await home.BearingAsync();
        var receipt = await admin.ControlledAsync(await admin.ReceiptWithAsync(home, ReceiptTestData.Line(bearing.Id, 3, 3, 0)));
        async Task<(ShelvingState, ShelvingState)> StateAsync() =>
            ((await admin.ReceiptAsync(receipt.Id)).Shelving, (await RowAsync(admin, home, receipt.Id)).Shelving);
        async Task ShelveAllAsync(StockWorld world, string shelf, int quantity)
        {
            var list = await admin.OpenedAsync(PutawayTestData.Open(world));
            await admin.ShelvedAsync(list.Header.Id, Assert.Single(list.Lines).Id, world.Bin(shelf).Id, quantity);
        }

        async Task SendAsync(StockWorld from, StockWorld to, string shelf, int quantity)
        {
            using var response = await admin.OpenTransferAsync(new OpenTransferRequest(
                StockOperationTestData.NewKey(), from.Branch.Id, to.Branch.Id, [new TransferProduct(bearing.Id, quantity)]));
            var transfer = await PickingTestData.ReadAsync<TransferDetail>(response);
            var list = await admin.TransferListOpenedAsync(transfer.Header.Id);
            using var picked = await admin.PickAsync(list.Header.Id, new PickLineRequest(Assert.Single(list.Lines).Id, from.Bin(shelf).Id, quantity));
            Assert.True(picked.IsSuccessStatusCode, await picked.Content.ReadAsStringAsync(Ct));
            await admin.DispatchedAsync(transfer.Header.Id);
            await admin.TakenOverAsync(transfer.Header.Id);
        }

        await ShelveAllAsync(home, "A-01", 3);
        await SendAsync(home, away, "A-01", 3);
        await ShelveAllAsync(away, "B-01", 3);
        var left = await StateAsync();

        await SendAsync(away, home, "B-01", 2);
        var back = await StateAsync();
        await ShelveAllAsync(home, "A-01", 2);

        Assert.Equal((ShelvingState.Shelved, ShelvingState.Shelved), left);
        Assert.Equal((ShelvingState.Waiting, ShelvingState.Waiting), back);
        Assert.Equal((ShelvingState.Shelved, ShelvingState.Shelved), await StateAsync());
    }

    [Fact]
    public async Task The_movement_history_names_a_shelving_by_its_list_code_links_to_it_and_filters_by_it()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        await world.ReceiveIntoIncomingAsync(bearing.Id, 2, world.Boxed);
        var list = await world.Admin.OpenedAsync(PutawayTestData.Open(world));
        var shelved = await world.Admin.ShelvedAsync(list.Header.Id, list.Lines[0].Id, world.Bin("AA01").Id, 2);

        var movement = (await world.Admin.MovementsAsync($"?productId={bearing.Id}")).Items.Single(m => m.Id == shelved.Operation.MovementId);
        var byCode = await world.Admin.MovementsAsync($"?document={list.Header.Code.ToLowerInvariant()}");
        var byKind = await world.Admin.MovementsAsync($"?documentKind=PutawayList&documentId={list.Header.Id}");

        Assert.Equal($"Raflama · {list.Header.Code}", movement.Document);
        Assert.Equal($"/raflama/{list.Header.Id}", movement.DocumentLink);
        Assert.Equal([shelved.Operation.MovementId], byCode.Items.Select(m => m.Id));
        Assert.Equal([shelved.Operation.MovementId], byKind.Items.Select(m => m.Id));
    }
}

/// <summary>Opening, shelving and closing a putaway list send Putaway (K10) with the list, over the real hub.</summary>
public sealed class PutawayLiveTests(LiveHubApiFactory factory) : IClassFixture<LiveHubApiFactory>
{
    [Fact]
    public async Task Opening_and_closing_a_list_send_putaway_with_the_list()
    {
        var admin = await factory.AdministratorAsync();
        var world = await StockWorld.CreateAsync(factory, admin.Http, true, "AA01");
        var bearing = await world.BearingAsync();
        await world.ReceiveIntoIncomingAsync(bearing.Id, 2, world.Boxed);
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        var list = await world.Admin.OpenedAsync(PutawayTestData.Open(world));
        await listener.WaitForAsync(s => s.Topic == LiveTopic.Putaway && s.DocumentId == list.Header.Id);
        await listener.WaitForNewAsync(s => s.Topic == LiveTopic.Putaway && s.DocumentId == list.Header.Id, async () =>
        {
            using var closed = await world.Admin.CloseAsync(list.Header.Id, "Yarın");
            Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        });
    }

    [Fact]
    public async Task A_shelving_sends_putaway_with_the_list()
    {
        var admin = await factory.AdministratorAsync();
        var world = await StockWorld.CreateAsync(factory, admin.Http, true, "AA01");
        var bearing = await world.BearingAsync();
        await world.ReceiveIntoIncomingAsync(bearing.Id, 2, world.Boxed);
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        var list = await world.Admin.OpenedAsync(PutawayTestData.Open(world));
        bool Ours(LiveSignal s) => s.Topic == LiveTopic.Putaway && s.DocumentId == list.Header.Id;
        await listener.WaitForAsync(Ours);

        await listener.WaitForNewAsync(Ours, () => world.Admin.ShelvedAsync(list.Header.Id, list.Lines[0].Id, world.Bin("AA01").Id, 1));
    }

    [Fact]
    public async Task Undoing_a_shelving_opens_its_completed_list_at_once_and_sends_putaway()
    {
        var admin = await factory.AdministratorAsync();
        var world = await StockWorld.CreateAsync(factory, admin.Http, true, "AA01");
        var bearing = await world.BearingAsync();
        await world.ReceiveIntoIncomingAsync(bearing.Id, 2, world.Boxed);
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        var list = await world.Admin.OpenedAsync(PutawayTestData.Open(world));
        bool Ours(LiveSignal s) => s.Topic == LiveTopic.Putaway && s.DocumentId == list.Header.Id;
        await listener.WaitForAsync(Ours);
        ShelveResult? shelved = null;
        await listener.WaitForNewAsync(Ours, async () =>
            shelved = await world.Admin.ShelvedAsync(list.Header.Id, list.Lines[0].Id, world.Bin("AA01").Id, 2));
        Assert.Equal(PutawayCloseKind.Completed, Assert.Single(await world.RowsAsync()).CloseKind);
        var wrong = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");

        await listener.WaitForNewAsync(Ours, async () =>
        {
            using var undone = await world.Admin.PostAsJsonAsync(
                $"/api/stock/movements/{shelved!.Operation.MovementId}/reverse", new ReverseMovementRequest(wrong.Id, null), TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, undone.StatusCode);
        });

        // Read from the table: no screen asked for the list in between.
        var row = Assert.Single(await world.RowsAsync());
        Assert.Equal(((DateTimeOffset?)null, (PutawayCloseKind?)null), (row.ClosedAt, row.CloseKind));
    }
}
