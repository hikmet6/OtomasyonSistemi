using System.Net;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;
using static Otomasyon.IntegrationTests.ReportExportTests;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-06, step 12: what of the transfers waits for someone at each end (Bekleyen İşler), and the two Excel files, which show
/// what the screen shows and nothing of the sender's stock to who sees only the receiver.
/// </summary>
public sealed class TransferWorkTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static readonly string[] Everything =
        [TransferPermissions.View, TransferPermissions.Create, TransferPermissions.Receive, TransferPermissions.Resolve, TransferPermissions.Export, PickListPermissions.Execute];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private static async Task<TransferDetail> WrittenAsync(Task<HttpResponseMessage> call)
    {
        using var response = await call;
        return await PickingTestData.ReadAsync<TransferDetail>(response);
    }

    private static async Task<TransferOperationResult> MovedAsync(Task<HttpResponseMessage> call)
    {
        using var response = await call;
        return await PickingTestData.ReadAsync<TransferOperationResult>(response);
    }

    /// <summary>The counts at both ends, each read by someone who works only there; the list of every state holds as many.</summary>
    private static async Task<(TransferSummary Sender, TransferSummary Receiver)> WaitingAsync(TransferRoute route, HttpClient sender, HttpClient receiver)
    {
        foreach (var (client, branch) in new[] { (sender, route.Source.Branch.Id), (receiver, route.Target.Branch.Id) })
        {
            var summary = await client.TransferSummaryAsync();
            Assert.Equal(summary, await client.TransferSummaryAsync(branch));
            var listed = new List<int>();
            foreach (var state in new[] { "topick", "awaitingvehicle", "incoming", "difference" })
            {
                listed.Add((await client.TransfersAsync("state=" + state)).Total);
            }

            Assert.Equal([summary.ToPick, summary.AwaitingVehicle, summary.Incoming, summary.Differences], listed);
        }

        // "Eksik var" in the list and on the page is the server's word for the missing goods the sender has to decide on.
        foreach (var shown in (await sender.TransfersAsync("state=all")).Items)
        {
            var detail = await sender.TransferAsync(shown.Id);
            var waits = (await sender.TransfersAsync("state=difference")).Items.Any(t => t.Id == shown.Id);
            Assert.Equal((shown.HasMissing, waits), (detail.Header.HasMissing, shown.HasMissing || detail.Surpluses.Any(s => s.State == TransferSurplusState.Open)));
        }

        return (await sender.TransferSummaryAsync(), await receiver.TransferSummaryAsync());
    }

    [Fact]
    public async Task Each_end_sees_the_work_that_waits_for_it_and_it_falls_away_when_done()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var (admin, product) = (route.Source.Admin, (await route.Source.BearingAsync()).Id);
        using var sender = await route.Source.OperatorAsync(Everything);
        using var receiver = await route.Target.OperatorAsync(Everything);
        var nothing = new TransferSummary(0, 0, 0, 0);
        async Task IsAsync(TransferSummary atSender, TransferSummary atReceiver) => Assert.Equal((atSender, atReceiver), await WaitingAsync(route, sender, receiver));
        await IsAsync(nothing, nothing);

        await route.Source.ReceiveAsync(product, "A-01", 20);
        route = route.For(await route.OpenedAsync(new TransferProduct(product, 10)));
        await IsAsync(new(1, 0, 0, 0), nothing);
        await route.PickedAsync(product, 4);
        await IsAsync(new(1, 1, 0, 0, Repeated: 1), nothing);
        await route.PickedAsync(product, 6);
        await IsAsync(new(0, 1, 0, 0), nothing);

        await admin.DispatchedAsync(route.Document.Id);
        await IsAsync(nothing, new(0, 0, 1, 0));

        // Seven came: the rest is the sender's to decide on, no longer a transfer to come.
        var goods = (await route.ReadAsync()).Goods[0];
        await MovedAsync(admin.ReceiveTransferAsync(route.Document.Id, new ReceiveTransferRequest(Key, [new(product, goods.ConditionId, 7)])));
        await IsAsync(new(0, 0, 0, 1), nothing);
        Assert.True((await receiver.TransferAsync(route.Document.Id)).Header.HasMissing);
        await MovedAsync(admin.LoseTransferAsync(route.Document.Id, new LoseTransferRequest(Key, [new(product, goods.ConditionId, 3)], "Bulunamadı")));
        await IsAsync(nothing, nothing);

        // Surplus goods of a finished transfer wait for the sender's answer, and once added for the receiver to take them over.
        var reported = await WrittenAsync(admin.ReportSurplusAsync(route.Document.Id, new ReportSurplusRequest(Key, product, 2)));
        await IsAsync(new(0, 0, 0, 1), nothing);
        await MovedAsync(admin.AddSurplusAsync(route.Document.Id, reported.Surpluses[0].Id, new AddSurplusRequest(Key)));
        await IsAsync(nothing, new(0, 0, 1, 0));
        Assert.False((await route.ReadAsync()).Header.HasMissing); // S-4: some came and some is on the way, but nothing is missing
        await admin.TakenOverAsync(route.Document.Id);
        await IsAsync(nothing, nothing);
        reported = await WrittenAsync(admin.ReportSurplusAsync(route.Document.Id, new ReportSurplusRequest(Key, product, 1)));
        await WrittenAsync(admin.RejectSurplusAsync(route.Document.Id, reported.Surpluses[0].Id, "Bizim değil"));
        await IsAsync(nothing, nothing);
    }

    /// <summary>Goods still missing stay the sender's work while added goods are on their way to the receiver.</summary>
    [Fact]
    public async Task Missing_goods_are_not_hidden_by_goods_added_afterwards()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var (admin, product) = (route.Source.Admin, (await route.Source.BearingAsync()).Id);
        await route.Source.ReceiveAsync(product, "A-01", 20);
        route = route.For(await route.OpenedAsync(new TransferProduct(product, 5)));
        await route.PickedAsync(product, 5);
        await admin.DispatchedAsync(route.Document.Id);
        var condition = (await route.ReadAsync()).Goods[0].ConditionId;
        await MovedAsync(admin.ReceiveTransferAsync(route.Document.Id, new ReceiveTransferRequest(Key, [new(product, condition, 4)])));
        var reported = await WrittenAsync(admin.ReportSurplusAsync(route.Document.Id, new ReportSurplusRequest(Key, product, 2)));
        await MovedAsync(admin.AddSurplusAsync(route.Document.Id, reported.Surpluses[0].Id, new AddSurplusRequest(Key)));

        Assert.Equal(new(0, 0, 0, 1), await admin.TransferSummaryAsync(route.Source.Branch.Id));
        Assert.Equal(new(0, 0, 1, 0), await admin.TransferSummaryAsync(route.Target.Branch.Id));
        Assert.True((await route.ReadAsync()).Header.HasMissing);
        await MovedAsync(admin.LoseTransferAsync(route.Document.Id, new LoseTransferRequest(Key, [new(product, condition, 1)], "Bulunamadı")));
        Assert.Equal(new(0, 0, 0, 0), await admin.TransferSummaryAsync(route.Source.Branch.Id));
    }

    [Fact]
    public async Task Where_one_only_looks_nothing_waits_and_a_location_one_does_not_see_is_refused()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.OpenedAsync(new TransferProduct(product, 1));
        await route.Source.ReceiveAsync(product, "A-01", 1);
        route = route.For(await route.OpenedAsync(new TransferProduct(product, 1)));
        await route.PickedAsync(product, 1);
        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        using var looking = await route.Source.OperatorAsync(Everything, BranchAccessLevel.View);
        using var elsewhere = await route.Target.OperatorAsync(Everything);
        using var without = await route.Source.OperatorAsync([TransferPermissions.Create]);

        Assert.Equal(new(0, 0, 0, 0), await looking.TransferSummaryAsync());
        Assert.Equal(0, (await looking.TransfersAsync("state=topick")).Total);
        Assert.Equal(1, (await looking.TransfersAsync("state=preparing")).Total);
        Assert.Equal(new(0, 0, 1, 0), await elsewhere.TransferSummaryAsync());
        foreach (var (client, query) in new[] { (elsewhere, $"?branchId={route.Source.Branch.Id}"), (without, string.Empty) })
        {
            using var refused = await client.GetAsync("/api/transfers/summary" + query, Ct);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }
    }

    /// <summary>T2-08, K14: the files of the transfers name the order the goods go to, that of the orders' goods what still comes.</summary>
    [Fact]
    public async Task The_files_name_the_order_of_bound_goods_and_what_comes_for_it()
    {
        var start = await TransferRoute.CreateAsync(factory);
        var product = (await start.Source.BearingAsync()).Id;
        await start.Source.ReceiveAsync(product, "A-01", 9);
        await start.Target.ReceiveAsync(product, "B-01", 1);
        var (order, route) = await start.FetchedAsync(await start.Target.OrderedAsync((product, 4)), (product, 3));
        await route.OpenedAsync(new TransferProduct(product, 1));
        var list = await route.Target.Admin.PickListOpenedAsync(order.Header.Id);
        await route.Target.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, route.Target.Bin("B-01").Id, 1));

        foreach (var key in new[] { "transferler", "transfer-satirlari" })
        {
            Assert.Equal([string.Empty, order.Header.Code], Column((await FileAsync(route.Source.Admin, key, $"branchId={route.Source.Branch.Id}")).Rows, "Sipariş no"));
        }

        var goods = (await FileAsync(route.Target.Admin, "gidecekler", $"branchId={route.Target.Branch.Id}")).Rows;
        Assert.Equal(("1", "3"), (Assert.Single(Column(goods, "Gidecekler")), Assert.Single(Column(goods, "Depodan gelen"))));
    }

    [Fact]
    public async Task The_files_write_the_transfers_and_their_products_as_the_screen_shows_them()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var admin = route.Source.Admin;
        var (first, second) = (await route.Source.BearingAsync(), await route.Source.BearingAsync());
        await route.Source.ReceiveAsync(first.Id, "A-01", 20);
        await route.Source.ReceiveAsync(second.Id, "A-01", 20);
        route = route.For(await route.OpenedAsync(new TransferProduct(first.Id, 10)));
        await route.PickedAsync(first.Id, 9);
        await admin.DispatchedAsync(route.Document.Id);
        var condition = (await route.ReadAsync()).Goods[0].ConditionId;
        await MovedAsync(admin.ReceiveTransferAsync(route.Document.Id, new ReceiveTransferRequest(Key, [new(first.Id, condition, 5)])));
        await MovedAsync(admin.LoseTransferAsync(route.Document.Id, new LoseTransferRequest(Key, [new(first.Id, condition, 1)], "Bulunamadı")));
        await MovedAsync(admin.KeepTransferAsync(route.Document.Id, new KeepTransferRequest(Key, [new(first.Id, condition, 2, route.Source.Bin("A-01").Id)], "Rafta kalmış")));
        var reported = await WrittenAsync(admin.ReportSurplusAsync(route.Document.Id, new ReportSurplusRequest(Key, second.Id, 3)));
        await MovedAsync(admin.AddSurplusAsync(route.Document.Id, reported.Surpluses[0].Id, new AddSurplusRequest(Key)));
        var waiting = await route.OpenedAsync(new TransferProduct(second.Id, 4));
        await route.For(waiting).PickedAsync(second.Id, 1);
        using var receiver = await route.Target.OperatorAsync(Everything);

        var here = $"branchId={route.Source.Branch.Id}";
        var (list, name) = await FileAsync(admin, "transferler", here);
        Assert.StartsWith("Transferler ", name, StringComparison.Ordinal);
        Assert.Equal([waiting.Header.Code, (await route.ReadAsync()).Header.Code], Column(list, "Transfer no"));
        Assert.Equal(["Hazırlanıyor", "Yolda"], Column(list, "Durum"));
        Assert.Equal(route.Target.Branch.Code, Column(list, "Teslim alan lokasyon").Distinct().Single());
        Assert.Equal(2, (await FileAsync(admin, "transferler", here + "&state=topick")).Rows.Count);

        var (lines, _) = await FileAsync(admin, "transfer-satirlari", here);
        Assert.Equal([second.InternalCode, first.InternalCode, second.InternalCode], Column(lines, "Ürün kodu"));
        Assert.Equal(route.Target.Branch.Code, Column(lines, "Teslim alan lokasyon").Distinct().Single());
        foreach (var (column, figures) in new (string, string[])[]
        {
            ("İstenen", ["4", "10", "0"]), ("Toplanan", ["1", "9", "0"]), ("Gönderilen", ["0", "9", "3"]), ("Sonradan eklenen", ["0", "0", "3"]),
            ("Teslim alınan", ["0", "5", "0"]), ("Gönderende kalan", ["0", "2", "0"]), ("Kayıp", ["0", "1", "0"]), ("Yolda", ["0", "1", "3"]),
        })
        {
            Assert.Equal(figures, Column(lines, column));
        }

        // The receiver reads the same transfers, but not what the sender has picked, and no shelf at all.
        var (seen, _) = await FileAsync(receiver, "transfer-satirlari", "state=all");
        Assert.Equal(Column(lines, "Yolda"), Column(seen, "Yolda"));
        Assert.All(Column(seen, "Toplanan"), cell => Assert.Empty(cell));
        Assert.DoesNotContain(lines.Concat(seen).Concat(list).SelectMany(r => r), cell => cell.Contains("A-01", StringComparison.Ordinal) || cell.Contains("A-02", StringComparison.Ordinal));
        using var elsewhere = await receiver.GetAsync($"/api/excel/exports/transfer-satirlari?{here}", Ct);
        using var unknown = await admin.GetAsync("/api/excel/exports/transferler?state=yarim", Ct);
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.BadRequest), (elsewhere.StatusCode, unknown.StatusCode));
    }
}
