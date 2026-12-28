using System.Reflection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The web client's transfer calls against the real API (T2-06): each reaches its endpoint and reads its answer. The client is
/// internal to the WebAssembly project (whose <c>Program</c> would clash with the API's), so it is made by reflection.
/// </summary>
public sealed class TransferClientTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    [Fact]
    public async Task Every_call_reaches_its_endpoint()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var type = Assembly.Load("Otomasyon.Web.Client").GetType("Otomasyon.Web.Client.HttpTransfersClient", throwOnError: true)!;
        var client = (ITransfersClient)Activator.CreateInstance(type, route.Source.Admin)!;
        var product = await route.Source.GreaseAsync();

        var opened = (await client.OpenAsync(route.Form(new TransferProduct(product.Id, 5)))).Value!;
        var id = opened.Header.Id;
        await route.For(opened).PickedAsync(product.Id, 5, receive: true);
        var waiting = (await client.ListOutgoingAsync(new(route.Source.Branch.Id, opened.Header.Code.ToLowerInvariant()))).Value!;
        Assert.Equal(id, Assert.Single(waiting.Items).TransferId);

        var back = await client.ReturnAsync(id, new(StockOperationTestData.NewKey(), [new(product.Id, 1, route.Source.Bin("A-02").Id)]));
        Assert.Equal(4, back.Value!.Transfer.Lines[0].InOutgoing);
        var read = (await client.GetAsync(id)).Value!;
        var left = await client.DispatchAsync(id, new(StockOperationTestData.NewKey(), TransferScreen.Leaving(read)));
        Assert.True(TransferScreen.MayReceive(left.Value!.Transfer));
        var slip = (await client.GetSlipAsync(id, left.Value.Slip!.Id)).Value!;
        Assert.Equal((left.Value.Slip.Code, 4m), (slip.Code, Assert.Single(slip.Lines).Quantity));
        Assert.Equal("Sevk fişi bulunamadı.", (await client.GetSlipAsync(id, Guid.NewGuid())).ErrorText);
        var goods = Assert.Single(left.Value.Transfer.Goods);
        var kept = await client.KeepAsync(id, new(StockOperationTestData.NewKey(), [new(product.Id, goods.ConditionId, 1, route.Source.Bin("A-02").Id)], "Araçtan indi"));
        var lost = await client.LoseAsync(id, new(StockOperationTestData.NewKey(), [new(product.Id, goods.ConditionId, 1)], "Kaybolmuş"));
        Assert.Equal((1m, 1m, 2m), (kept.Value!.Transfer.Lines[0].Kept, lost.Value!.Transfer.Lines[0].Lost, lost.Value.Transfer.Lines[0].OnTheWay));
        var came = await client.ReceiveAsync(id, lost.Value.Transfer.Arrival());
        Assert.Equal(TransferStatus.Received, came.Value!.Transfer.Header.Status);

        var first = (await client.ReportSurplusAsync(id, new(StockOperationTestData.NewKey(), product.Id, 1))).Value!.Surpluses[0];
        var second = (await client.ReportSurplusAsync(id, new(StockOperationTestData.NewKey(), product.Id, 1, Note: "Bir daha"))).Value!.Surpluses[0];
        Assert.Equal(TransferSurplusState.Rejected, (await client.RejectSurplusAsync(id, second.Id, new("Bizden çıkmadı"))).Value!.Surpluses[0].State);
        var added = await client.AddSurplusAsync(id, first.Id, new(StockOperationTestData.NewKey(), route.Source.Bin("A-02").Id));
        Assert.Equal((TransferStatus.OnTheWay, true), (added.Value!.Transfer.Header.Status, added.Value.Slip is not null));
        Assert.Equal(TransferStatus.Received, (await client.ReceiveAsync(id, added.Value.Transfer.Arrival())).Value!.Transfer.Header.Status);

        var other = (await client.OpenAsync(route.Form(new TransferProduct(product.Id, 1)))).Value!;
        Assert.Equal(TransferStatus.Cancelled, (await client.CancelAsync(other.Header.Id, new("Vazgeçildi"))).Value!.Header.Status);

        await route.Source.ReceiveAsync(product.Id, BinAreas.IncomingCode, 2);
        var on = await client.SendIncomingAsync(new(StockOperationTestData.NewKey(), route.Source.Branch.Id, route.Target.Branch.Id, [new(product.Id, 2)]));
        Assert.Equal(2m, on.Value!.Transfer.Lines[0].InOutgoing);
        var third = on.Value.Transfer.Header.Id;

        Assert.Equal([id], await CodesAsync(new(TransferState.Closed, TransferDirection.In, route.Target.Branch.Id, opened.Header.Code)));
        Assert.Equal([third, other.Header.Id, id], await CodesAsync(new(TransferState.All, TransferDirection.Out, route.Source.Branch.Id)));
        foreach (var state in Enum.GetValues<TransferState>())
        {
            foreach (var direction in Enum.GetValues<TransferDirection>())
            {
                Assert.True((await client.ListAsync(new(state, direction))).Succeeded, $"{state} {direction}");
            }
        }

        async Task<IEnumerable<Guid>> CodesAsync(TransferQuery query) => (await client.ListAsync(query)).Value!.Items.Select(t => t.Id);
    }
}
