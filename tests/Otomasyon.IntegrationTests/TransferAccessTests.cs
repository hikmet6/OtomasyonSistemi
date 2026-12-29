using System.Net;
using System.Text.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-06, K9, K15, K16: both ends see a transfer and nobody else; the sender opens and cancels it; what the other end does
/// not need of the sender's stock is not sent to it, and a price, a cost or a supplier to nobody.
/// </summary>
public sealed class TransferAccessTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static readonly string[] Viewer = [TransferPermissions.View];

    private static readonly string[] Sender = [TransferPermissions.View, TransferPermissions.Create];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<TransferRoute> RouteAsync() => TransferRoute.CreateAsync(factory);

    [Fact]
    public async Task Either_end_reads_it_and_a_third_location_does_not()
    {
        var route = await RouteAsync();
        var product = await route.Source.BearingAsync();
        await route.Source.ReceiveAsync(product.Id, "A-01", 5);
        route = route.For(await route.OpenedAsync(new TransferProduct(product.Id, 4)));
        await route.PickedAsync(product.Id, 3);
        var third = await StockWorld.CreateAsync(factory, route.Source.Admin, true, "C-01");
        using var here = await route.Source.OperatorAsync(Viewer, BranchAccessLevel.View);
        using var there = await route.Target.OperatorAsync(Viewer, BranchAccessLevel.View);
        using var elsewhere = await third.OperatorAsync(Viewer);
        using var nothing = await route.Source.OperatorAsync([InventoryPermissions.StockView]);

        foreach (var client in new[] { here, there })
        {
            Assert.Equal([route.Document.Id], (await client.TransfersAsync(string.Empty)).Items.Select(t => t.Id));
            Assert.Equal(route.Document.Id, (await client.TransferAsync(route.Document.Id)).Header.Id);
        }

        Assert.Empty((await here.TransfersAsync("direction=in")).Items);
        Assert.Empty((await there.TransfersAsync("direction=out")).Items);
        Assert.Single((await there.TransfersAsync("direction=in")).Items);
        Assert.Empty((await elsewhere.TransfersAsync(string.Empty)).Items);
        foreach (var (client, path) in new[]
        {
            (elsewhere, $"/api/transfers/{route.Document.Id}"), (there, $"/api/transfers?branchId={route.Source.Branch.Id}"),
            (nothing, $"/api/transfers/{route.Document.Id}"), (nothing, "/api/transfers"),
        })
        {
            using var refused = await client.GetAsync(path, Ct);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        // What lies in the sender's Gidecekler is the sender's stock.
        Assert.Equal(3m, Assert.Single((await here.TransferAsync(route.Document.Id)).Lines).InOutgoing);
        Assert.Null(Assert.Single((await there.TransferAsync(route.Document.Id)).Lines).InOutgoing);
    }

    [Fact]
    public async Task The_answers_carry_no_shelf_price_cost_or_supplier()
    {
        var route = await RouteAsync();
        var product = await route.Source.BearingAsync();
        await route.For(await route.OpenedAsync(new TransferProduct(product.Id, 4))).PickedAsync(product.Id, 1, receive: true);
        var item = Assert.Single((await route.Source.Admin.TransfersAsync($"branchId={route.Source.Branch.Id}")).Items);

        foreach (var path in new[] { $"/api/transfers/{item.Id}", $"/api/transfers?branchId={route.Source.Branch.Id}" })
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Collect(JsonDocument.Parse(await route.Source.Admin.GetStringAsync(path, Ct)).RootElement, names);
            Assert.DoesNotContain(names, n => new[] { "bin", "price", "cost", "supplier", "available", "party" }.Any(w => n.Contains(w, StringComparison.OrdinalIgnoreCase)));
        }

        static void Collect(JsonElement element, HashSet<string> names)
        {
            foreach (var child in element.ValueKind == JsonValueKind.Array ? element.EnumerateArray() : Enumerable.Empty<JsonElement>())
            {
                Collect(child, names);
            }

            foreach (var property in element.ValueKind == JsonValueKind.Object ? element.EnumerateObject() : Enumerable.Empty<JsonProperty>())
            {
                // The sender's own shelves, for who puts the goods back there (T2-09, K6); the receiver gets none (PutBackListTests).
                if (property.Name != "held")
                {
                    names.Add(property.Name);
                    Collect(property.Value, names);
                }
            }
        }
    }

    /// <summary>P-18: who picks at the sending location opens the list without a word on the transfer itself.</summary>
    [Fact]
    public async Task Opening_the_pick_list_needs_only_Topla_at_the_sending_location()
    {
        var route = await RouteAsync();
        var product = await route.Source.BearingAsync();
        await route.Source.ReceiveAsync(product.Id, "A-01", 5);
        var id = (await route.OpenedAsync(new TransferProduct(product.Id, 5))).Header.Id;
        string[] picking = [TransferPermissions.View, PickListPermissions.Execute];
        using var picker = await route.Source.OperatorAsync(picking);
        using var watcher = await route.Source.OperatorAsync(picking, BranchAccessLevel.View);
        using var other = await route.Target.OperatorAsync(picking);

        foreach (var client in new[] { watcher, other })
        {
            var seen = await client.TransferAsync(id);
            Assert.Equal((false, false), (seen.CanSend, seen.CanPick));
            using var refused = await client.OpenTransferListAsync(id);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        var shown = await picker.TransferAsync(id);
        Assert.Equal((false, true), (shown.CanSend, shown.CanPick));
        Assert.True((await picker.TransferListOpenedAsync(id)).Header.IsOpen);
    }

    /// <summary>K12, K13, K15: each end does its own step, and learns nothing of the other end's shelves from the answer.</summary>
    [Fact]
    public async Task The_sender_sends_the_vehicle_and_the_receiver_takes_the_goods_over()
    {
        var route = await RouteAsync();
        var product = await route.Source.BearingAsync();
        await route.Source.ReceiveAsync(product.Id, "A-01", 5);
        route = route.For(await route.OpenedAsync(new TransferProduct(product.Id, 5)));
        await route.PickedAsync(product.Id, 5);
        var id = route.Document.Id;
        string[] receiving = [TransferPermissions.View, TransferPermissions.Receive];
        using var sender = await route.Source.OperatorAsync(Sender);
        using var receiver = await route.Target.OperatorAsync(receiving);
        using var senderReceiving = await route.Source.OperatorAsync(receiving);
        using var receiverSending = await route.Target.OperatorAsync(Sender);
        using var watcher = await route.Target.OperatorAsync(receiving, BranchAccessLevel.View);
        using var viewer = await route.Source.OperatorAsync(Viewer);

        (bool, bool, bool) May(TransferDetail t) => (t.CanSend, t.CanPick, t.CanReceive);
        Assert.Equal((true, false, false), May(await sender.TransferAsync(id)));
        Assert.Equal((false, false, true), May(await receiver.TransferAsync(id)));
        foreach (var client in new[] { senderReceiving, receiverSending, watcher, viewer })
        {
            Assert.Equal((false, false, false), May(await client.TransferAsync(id)));
        }

        Assert.Empty((await receiver.TransferAsync(id)).Goods);
        var departure = (await sender.TransferAsync(id)).Departure();
        foreach (var client in new[] { receiver, receiverSending, viewer })
        {
            using var refused = await client.DispatchTransferAsync(id, departure);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        await sender.DispatchedAsync(id);
        Assert.Null(Assert.Single((await receiver.TransferAsync(id)).Goods).InOutgoing);
        var arrival = (await receiver.TransferAsync(id)).Arrival();
        foreach (var client in new[] { sender, senderReceiving, receiverSending, watcher })
        {
            using var refused = await client.ReceiveTransferAsync(id, arrival);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        var taken = await receiver.TakenOverAsync(id);
        Assert.All(taken.Operation.Lines, l => Assert.Equal(((Guid?)null, (Guid?)route.Target.Area(BinKind.Incoming).Id), (l.FromBinId, l.ToBinId)));
    }

    [Fact]
    public async Task Only_who_works_at_the_sending_location_opens_and_cancels()
    {
        var route = await RouteAsync();
        var product = await route.Source.BearingAsync();
        var form = route.Form(new TransferProduct(product.Id, 1));
        using var sender = await route.Source.OperatorAsync(Sender);
        using var watcher = await route.Source.OperatorAsync(Sender, BranchAccessLevel.View);
        using var receiver = await route.Target.OperatorAsync(Sender);
        using var viewer = await route.Source.OperatorAsync(Viewer);

        // No access to the receiving location is asked for.
        using var opened = await sender.OpenTransferAsync(form);
        Assert.Equal(HttpStatusCode.Created, opened.StatusCode);
        var id = (await PickingTestData.ReadAsync<TransferDetail>(opened)).Header.Id;
        foreach (var client in new[] { watcher, receiver, viewer })
        {
            using var open = await client.OpenTransferAsync(form with { IdempotencyKey = StockOperationTestData.NewKey() });
            using var cancel = await client.CancelTransferAsync(id, "Deneme");
            Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (open.StatusCode, cancel.StatusCode));
        }

        using var cancelled = await sender.CancelTransferAsync(id, "Vazgeçildi");
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
    }
}
