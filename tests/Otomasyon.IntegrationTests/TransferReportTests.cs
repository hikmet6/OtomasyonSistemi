using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Modules.Reporting.Persistence;
using Otomasyon.Web.Ui.Reports;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-06, K14, K15: Hareket Geçmişi names a transfer by its code and shows its arrival to both locations and everything else
/// to the sender alone; the stock reports name it too; the batch's cost follows the goods to the location that took them over.
/// </summary>
public sealed class TransferReportTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static readonly string[] Reader = [InventoryPermissions.MovementsView, InventoryPermissions.MovementsExport, InventoryPermissions.MovementsReverse, InventoryPermissions.StockView];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A transfer of 5, picked, sent and 3 of it taken over; the ids of its three movements.</summary>
    private async Task<(TransferRoute Route, string Code, Guid Product, Guid Batch, Guid Picked, Guid Sent, Guid Taken)> TakenOverAsync()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = await route.Source.BearingAsync();
        var received = await route.Source.ReceiveAsync(product.Id, "A-01", 5, condition: route.Source.Boxed);
        var opened = await route.OpenedAsync(new TransferProduct(product.Id, 5));
        route = route.For(opened);
        var picked = await route.PickedAsync(product.Id, 5);
        var sent = await route.Source.Admin.DispatchedAsync(route.Document.Id);
        var taken = await route.Source.Admin.TakenOverAsync(route.Document.Id, new TransferGoodsLine(product.Id, route.Source.Boxed, 3));
        return (route, opened.Header.Code, product.Id, received.Lines[0].BatchId, picked.MovementId, sent.Operation.MovementId, taken.Operation.MovementId);
    }

    [Fact]
    public async Task The_arrival_is_at_both_locations_and_the_rest_at_the_sender()
    {
        var (route, code, product, _, picked, sent, taken) = await TakenOverAsync();
        var (from, to) = (route.Source.Branch, route.Target.Branch);
        using var here = await route.Source.OperatorAsync(Reader);
        using var there = await route.Target.OperatorAsync(Reader);
        var admin = route.Source.Admin;

        var all = (await admin.MovementsAsync($"?document={code}")).Items;
        Assert.Equal([taken, sent, picked], all.Select(m => m.Id));
        Assert.All(all, m => Assert.Equal(($"Transfer · {code}", $"/transferler/{route.Document.Id}", from.Code), (m.Document, m.DocumentLink, m.BranchCode)));
        Assert.Equal([(to.Id, to.Code), (null, null), (null, null)], all.Select(m => (m.ToBranchId, m.ToBranchCode)));

        // Every read that is filtered by location, for who sees one of the two, and with the location named.
        foreach (var (client, location, expected) in new (HttpClient, Guid, Guid[])[]
        {
            (here, from.Id, [taken, sent, picked]), (there, to.Id, [taken]), (admin, from.Id, [taken, sent, picked]), (admin, to.Id, [taken]),
        })
        {
            string[] located = [$"?productId={product}&documentKind=Transfer&branchId={location}", $"?document={code}&branchId={location}"];
            foreach (var query in client == admin ? located : [$"?productId={product}&documentKind=Transfer", .. located])
            {
                var (rows, lines) = (await client.MovementsAsync(query), await client.MovementLinesAsync(query));
                Assert.Equal((expected.Length, expected.Length), (rows.Total, lines.Total));
                Assert.Equal((expected, expected), (rows.Items.Select(m => m.Id).ToArray(), lines.Items.Select(l => l.MovementId).ToArray()), Pairs);
            }
        }

        Assert.Equal(route.Source.AdminId, Assert.Single(await there.ReportAsync<List<MovementUserInfo>>("/reports/movements/users")).Id);
        foreach (var (client, movement, status) in new[]
        {
            (there, taken, HttpStatusCode.OK), (there, sent, HttpStatusCode.Forbidden), (there, picked, HttpStatusCode.Forbidden), (here, picked, HttpStatusCode.OK),
        })
        {
            using var response = await client.GetAsync($"/api/reports/movements/{movement}", Ct);
            Assert.Equal(status, response.StatusCode);
        }

        // Each side of the line is at its own location; a transfer's steps are not undone from here.
        var detail = await there.MovementAsync(taken);
        var line = Assert.Single(detail.Lines);
        Assert.Equal(($"Yoldaki {code} · {from.Code} · Kutulu", $"Gelenler · {to.Code} · Kutulu"), (line.Source, line.Target));
        Assert.Equal((from.Code, to.Code, to.Code, false), (line.BranchCode, line.ToBranchCode, detail.Header.ToBranchCode, detail.CanReverse));
        Assert.Equal(($"Gidecekler {code} · {from.Code} · Kutulu", $"Yoldaki {code} · {from.Code} · Kutulu"),
            (Assert.Single((await here.MovementAsync(sent)).Lines).Source, Assert.Single((await here.MovementAsync(sent)).Lines).Target));
        Assert.False((await here.MovementAsync(sent)).CanReverse);
    }

    /// <summary>
    /// T2-08, K14: goods taken over into an order's Gidecekler came under the transfer's document, and the order's history shows
    /// them too: the arrival alone, by its code and by its id, in both lists and the files, to who sees where they arrived.
    /// </summary>
    [Fact]
    public async Task What_came_for_an_order_is_seen_from_the_order_as_from_the_transfer()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).OnTheWayAsync(8, 3);
        order = await route.ChangedAsync(order, product, 2);
        var taken = (await route.Target.Admin.TakenOverAsync(route.Document.Id)).Operation.MovementId;
        var given = (await route.DeliveredAsync(order, product, 2)).Operation!.MovementId;
        var (code, transfer) = (order.Header.Code, (await route.ReadAsync()).Header.Code);
        using var there = await route.Target.OperatorAsync(Reader);
        var admin = route.Source.Admin;

        var detail = await there.MovementAsync(taken);
        Assert.Equal((MovementTexts(transfer), 2), (detail.Header.Document, detail.Lines.Count));
        Assert.Equal(
            [$"Gelenler · {route.Target.Branch.Code} · Kutulu", $"Gidecekler {code} · {route.Target.Branch.Code} · Kutulu"],
            detail.Lines.Select(l => l.Target).Order(StringComparer.Ordinal));

        foreach (var client in new[] { admin, there })
        {
            foreach (var query in new[] { $"?document={code}", $"?documentKind=CustomerOrder&documentId={order.Header.Id}" })
            {
                Assert.Equal([given, taken], (await client.MovementsAsync(query)).Items.Select(m => m.Id));
                var lines = (await client.MovementLinesAsync(query)).Items;
                Assert.Equal([given, taken], lines.Select(l => l.MovementId));
                Assert.Equal((2m, $"Gidecekler {code} · {route.Target.Branch.Code} · Kutulu"), (lines[1].Quantity, lines[1].Target));
            }

            Assert.Equal([taken], (await client.MovementsAsync($"?document={code}&documentKind=Transfer")).Items.Select(m => m.Id));
            Assert.Contains(taken, (await client.MovementsAsync($"?document={transfer}")).Items.Select(m => m.Id));
        }

        foreach (var key in new[] { "hareketler", "hareket-satirlari" })
        {
            Assert.Equal(3, (await ReportExportTests.FileAsync(admin, key, $"document={code}")).Rows.Count);
        }

        static string MovementTexts(string transferCode) => $"Transfer · {transferCode}";
    }

    /// <summary>
    /// "Hareketleri gör" sends the document's kind beside its code: what the depot sent under its own document stays in both
    /// lists, their counts and their files; for an Ayırma that became an order too, whose goods lie under the kind it was written
    /// with.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_way_from_an_order_to_its_movements_keeps_what_came_for_it(bool? oldReservation)
    {
        var start = await TransferRoute.CreateAsync(factory);
        var product = (await start.Source.BearingAsync()).Id;
        await start.Source.ReceiveAsync(product, "A-01", 5);
        var own = 0;
        OrderDetail order;
        if (oldReservation is { } old)
        {
            var (shop, customer) = (start.Target, await start.Target.Admin.CreatePartyAsync(isSupplier: false));
            await shop.ReceiveAsync(product, "B-01", 1);
            var form = StockOperationTestData.Reservation(shop, customer.Id, new OperationLine(product, 1));
            var id = old ? await shop.OldReservationAsync(form, "AYR-" + Random.Shared.Next(100_000, 999_999)) : (await shop.Admin.ReservedAsync(form)).Order.Header.Id;
            order = await shop.Admin.ReservationAsync(id);
            order = (await shop.Admin.ActedAsync(id, "convert", new ConvertOrderRequest(StockOperationTestData.NewKey(), order.Header.Version))).Order;
            order = await start.ChangedAsync(order, product, 3);
            own = 1; // What was set aside in the shop.
        }
        else
        {
            order = await start.Target.OrderedAsync((product, 2));
        }

        (order, var route) = await start.FetchedAsync(order, (product, 2));
        await route.Source.PostedAsync(route.Picking(product, 2));
        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        var taken = (await route.Target.Admin.TakenOverAsync(route.Document.Id)).Operation.MovementId;
        Assert.Equal(oldReservation == true ? DocumentKind.Reservation : DocumentKind.CustomerOrder, order.Header.DocumentKind);
        await route.DeliveredAsync(order, product, 2);

        var filters = ReportTexts.ReadMovementAddress(ReportTexts.ParseQuery(ReportTexts.DocumentMovements(order.Header.DocumentKind, order.Header.Code))).Filters();
        var admin = route.Source.Admin;
        var movements = await admin.MovementsAsync("?" + filters);
        var lines = await admin.MovementLinesAsync("?" + filters);
        Assert.Equal((2 + own, 2 + own), (movements.Total, lines.Total));
        Assert.Contains(taken, movements.Items.Select(m => m.Id));
        Assert.Contains(taken, lines.Items.Select(l => l.MovementId));
        foreach (var key in new[] { "hareketler", "hareket-satirlari" })
        {
            Assert.Equal(3 + own, (await ReportExportTests.FileAsync(admin, key, filters!)).Rows.Count);
        }

        // Another kind than the document's asks for its movements of that kind, in the lines too.
        Assert.Equal([taken], (await admin.MovementLinesAsync($"?document={order.Header.Code}&documentKind=Transfer")).Items.Select(l => l.MovementId));
        Assert.Empty((await admin.MovementsAsync($"?document={order.Header.Code}&documentKind=GoodsReceipt")).Items);
    }

    /// <summary>The history of an order finds what came for it by an index of its own, not by reading the ledger through.</summary>
    [Fact]
    public async Task What_came_for_an_order_is_found_by_its_index()
    {
        await using var own = new OtomasyonApiFactory();
        var (order, route, _) = await (await TransferRoute.CreateAsync(own)).OnTheWayAsync(5, 2);
        await route.Target.Admin.TakenOverAsync(route.Document.Id);
        await using var scope = own.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

        // Held open: LocalDB closes a database nobody is connected to (another test class clears the pools) and empties these counts.
        await db.Database.OpenConnectionAsync(Ct);

        // The optimizer reads a table of a few rows through whatever its indexes are; this tells it of a ledger some years old.
        await db.Database.ExecuteSqlRawAsync(
            "UPDATE STATISTICS inventory.StockMovementLines WITH ROWCOUNT = 1000000, PAGECOUNT = 25000; "
            + "UPDATE STATISTICS inventory.StockMovements WITH ROWCOUNT = 300000, PAGECOUNT = 8000;", Ct);

        foreach (var read in new Func<Task>[]
        {
            () => route.Source.Admin.MovementsAsync($"?document={order.Header.Code}"),
            () => route.Source.Admin.MovementLinesAsync($"?document={order.Header.Code}"),
            () => route.Source.Admin.MovementsAsync($"?document={order.Header.Code}&documentKind=CustomerOrder"),
            () => route.Source.Admin.MovementLinesAsync($"?document={order.Header.Code}&documentKind=CustomerOrder"),
        })
        {
            var before = await SeeksAsync();
            await read();
            Assert.True(await SeeksAsync() > before);
        }

        Task<int> SeeksAsync() => db.Database.SqlQuery<int>($"""
            SELECT CAST(ISNULL(SUM(s.user_seeks), 0) AS int) AS [Value] FROM sys.dm_db_index_usage_stats s
            JOIN sys.indexes i ON i.object_id = s.object_id AND i.index_id = s.index_id
            WHERE s.database_id = DB_ID() AND i.name = {InventoryDbContext.LineTargetDocumentIndex}
            """).SingleAsync(Ct);
    }

    /// <summary>E-5: the text names the sender's Yoldaki, but the id of a place goes only to who may see its location.</summary>
    [Fact]
    public async Task The_bin_of_a_side_is_named_by_id_only_to_who_sees_its_location()
    {
        var (route, code, _, _, _, _, taken) = await TakenOverAsync();
        using var here = await route.Source.OperatorAsync(Reader);
        using var there = await route.Target.OperatorAsync(Reader);
        Guid? yolda = route.Source.Area(BinKind.InTransit).Id, gelenler = route.Target.Area(BinKind.Incoming).Id;

        foreach (var (client, expected) in new (HttpClient, (Guid?, Guid?))[] { (here, (yolda, null)), (there, (null, gelenler)), (route.Source.Admin, (yolda, gelenler)) })
        {
            var listed = (await client.MovementLinesAsync($"?document={code}&kind=TransferReceipt")).Items;
            var opened = (await client.MovementAsync(taken)).Lines;
            Assert.Equal([expected, expected], new[] { Assert.Single(listed), Assert.Single(opened) }.Select(l => (l.FromBinId, l.ToBinId)));
        }
    }

    private static bool Pairs((Guid[] Rows, Guid[] Lines) one, (Guid[] Rows, Guid[] Lines) other) =>
        one.Rows.SequenceEqual(other.Rows) && one.Lines.SequenceEqual(other.Lines);

    [Fact]
    public async Task The_files_say_where_the_goods_arrived()
    {
        var (route, code, _, _, _, _, _) = await TakenOverAsync();

        foreach (var key in new[] { "hareketler", "hareket-satirlari" })
        {
            var (rows, _) = await ReportExportTests.FileAsync(route.Source.Admin, key, $"document={code}");
            Assert.Equal(Enumerable.Repeat(route.Source.Branch.Code, 3), ReportExportTests.Column(rows, "Lokasyon"));
            Assert.Equal([route.Target.Branch.Code, string.Empty, string.Empty], ReportExportTests.Column(rows, "Varış lokasyonu"));
        }
    }

    [Fact]
    public async Task The_stock_reports_name_the_transfer_the_goods_are_under()
    {
        var (route, code, product, _, _, _, _) = await TakenOverAsync();
        var yolda = route.Source.Area(BinKind.InTransit).Id;

        var row = Assert.Single((await route.Source.Admin.BinContentsReportAsync($"?branchId={route.Source.Branch.Id}&binId={yolda}")).Items);
        var contents = (await route.Source.Admin.GetFromJsonAsync<BinContents>($"/api/stock/bins/{yolda}/contents", Ct))!.Rows;

        Assert.Equal((product, 2m, $"Transfer · {code}", $"/transferler/{route.Document.Id}"), (row.ProductId, row.Quantity, row.Document, row.DocumentLink));
        Assert.Equal(code, Assert.Single(contents).DocumentCode);
    }

    /// <summary>K14, D-4: the receiver sees and writes the cost of what it took over, and the sender still does; who took nothing over does not.</summary>
    [Fact]
    public async Task The_cost_of_a_batch_follows_it_to_the_location_that_took_it_over()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = await route.Source.BearingAsync();
        await route.OnTheWayAsync(product.Id, 4);
        var batch = (await route.Source.QuantsAsync(product.Id))[0].BatchId;
        using var here = await route.Source.OperatorAsync([InventoryPermissions.CostView]);
        using var there = await route.Target.OperatorAsync([InventoryPermissions.CostView]);
        using var watcher = await route.Target.OperatorAsync([InventoryPermissions.CostView], BranchAccessLevel.View);
        var url = $"/api/stock/batches/{batch}/cost";
        async Task<(HttpStatusCode, HttpStatusCode)> TryAsync(HttpClient client, int sequence)
        {
            using var read = await client.GetAsync(url, Ct);
            using var write = await client.PostAsJsonAsync(url, new SetBatchCostRequest(5m, null, null, sequence), Ct);
            return (read.StatusCode, write.StatusCode);
        }

        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), await TryAsync(there, 0));
        await route.ReceivedAsync(product.Id, 1);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.Forbidden), await TryAsync(watcher, 0));
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), await TryAsync(there, 0));
        using var sender = await here.GetAsync(url, Ct);
        Assert.Equal(HttpStatusCode.OK, sender.StatusCode);
        Assert.Equal(5m, (await sender.Content.ReadFromJsonAsync<BatchCostDetail>(Ct))!.UnitCost);
    }

    [Fact]
    public async Task The_views_go_back_to_one_location_and_up_again()
    {
        var (_, code, _, _, _, _, taken) = await TakenOverAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        var migrator = db.GetService<IMigrator>();
        Task<int> Columns() => ReportingModuleTests.ScalarAsync(factory,
            "SELECT COUNT(*) FROM sys.columns WHERE name = 'ToBranchId' AND object_id IN (OBJECT_ID('reporting.Movements'), OBJECT_ID('reporting.MovementLines'))");
        Task<int> Codes() => ReportingModuleTests.ScalarAsync(factory, $"SELECT COUNT(*) FROM [reporting].[Documents] WHERE [Code] = '{code}'");

        await migrator.MigrateAsync(db.Database.GetMigrations().Single(m => m.EndsWith("_AddSalePriceViews", StringComparison.Ordinal)), Ct);
        var down = (await Columns(), await Codes());
        await migrator.MigrateAsync(cancellationToken: Ct);

        Assert.Equal(((0, 0), (2, 1)), (down, (await Columns(), await Codes())));
        Assert.Equal(code, await db.Movements.Where(m => m.MovementId == taken).Select(m => m.DocumentCode).SingleAsync(Ct));
    }
}
