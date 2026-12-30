using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Inventory;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A list that grows while its Excel file is read (engine review of T2-04, E-2): every page comes from one snapshot, so no
/// row is in the file twice and none is missing.
/// </summary>
public sealed class InventoryExportSnapshotTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_paged_lists_are_read_as_they_stood_at_the_first_page()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 50);
        async Task OpenAsync() => await world.Admin.PickListOpenedAsync((await world.OrderedAsync((product, 1))).Header.Id);
        for (var i = 0; i < 3; i++)
        {
            await OpenAsync();
        }

        foreach (var key in new[] { "toplama-listeleri", "toplama-satirlari" })
        {
            var before = await ReadAsync(world, key, 100);
            var paged = await ReadAsync(world, key, 2, OpenAsync);

            Assert.Equal(before.Select(r => r[0]), paged.Select(r => r[0]));
            Assert.Equal(before.Count + 1, (await ReadAsync(world, key, 100)).Count);
        }
    }

    /// <summary>T2-06: a transfer opened while the file is read is not in it, and moves none of the others to another page.</summary>
    [Fact]
    public async Task The_transfers_are_read_as_they_stood_at_the_first_page()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        async Task OpenAsync() => await route.OpenedAsync(new TransferProduct(product, 1));
        for (var i = 0; i < 3; i++)
        {
            await OpenAsync();
        }

        var before = await ReadAsync(route.Source, "transferler", 100);
        var paged = await ReadAsync(route.Source, "transferler", 2, OpenAsync);
        Assert.Equal(before.Select(r => r[0]), paged.Select(r => r[0]));
        Assert.Equal(before.Count + 1, (await ReadAsync(route.Source, "transferler", 100)).Count);
    }

    /// <summary>T2-05, K14: a mark written while the file is read is not in it.</summary>
    [Fact]
    public async Task The_not_found_report_is_read_as_it_stood_at_the_first_page()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 50);
        async Task MarkAsync()
        {
            var list = await world.Admin.PickListOpenedAsync((await world.OrderedAsync((product, 1))).Header.Id);
            await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], world.Bin("A-01").Id);
        }

        for (var i = 0; i < 3; i++)
        {
            await MarkAsync();
        }

        static IEnumerable<object?> Lists(List<IReadOnlyList<object?>> rows) => rows.Select(r => r[13]);
        var before = await ReadAsync(world, "bulunamayanlar", 100);
        Assert.All(Lists(before), code => Assert.StartsWith("TL-", (string)code!, StringComparison.Ordinal));
        Assert.Equal(Lists(before), Lists(await ReadAsync(world, "bulunamayanlar", 2, MarkAsync)));
        Assert.Equal(4, (await ReadAsync(world, "bulunamayanlar", 100)).Count);
    }

    /// <summary>The older lists (orders, counts, putaway, goods receipt) are read the same way: a row written meanwhile is not in the file.</summary>
    [Theory]
    [InlineData("siparisler")]
    [InlineData("sayimlar")]
    [InlineData("sayim-farklari")]
    [InlineData("raflama-listeleri")]
    [InlineData("raflama-satirlari")]
    [InlineData("mal-kabuller")]
    [InlineData("mal-kabul-kalemleri")]
    [InlineData("uyusmazliklar")]
    public async Task The_older_lists_are_read_as_they_stood_at_the_first_page(string key)
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02", "A-03", "A-04");
        var product = (await world.BearingAsync()).Id;
        var written = 0;
        async Task WriteAsync()
        {
            written++;
            switch (key)
            {
                case "siparisler":
                    await world.OrderedAsync((product, 1));
                    break;
                case "sayimlar":
                    await world.Admin.StartedAsync(world.Bin($"A-0{written}").Id);
                    break;
                case "sayim-farklari":
                    await world.CountedAndApprovedAsync($"A-0{written}", CountTestData.Pile(product, 1, world.Boxed));
                    break;
                case "raflama-listeleri" or "raflama-satirlari":
                    await world.ReceiveIntoIncomingAsync(product, 1);
                    await world.Admin.OpenedAsync(PutawayTestData.Open(world));
                    break;
                default: // 5 on the paper, 4 came: a discrepancy
                    await world.Admin.ControlledAsync(await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(product, 5, 4, 0)));
                    break;
            }
        }

        for (var i = 0; i < 3; i++)
        {
            await WriteAsync();
        }

        static IEnumerable<string> Texts(List<IReadOnlyList<object?>> rows) => rows.Select(r => string.Join('|', r));
        var before = await ReadAsync(world, key, 100);
        var paged = await ReadAsync(world, key, 2, WriteAsync);

        Assert.Equal(3, before.Count);
        Assert.Equal(Texts(before), Texts(paged));
        Assert.Equal(4, (await ReadAsync(world, key, 100)).Count);
    }

    /// <summary>
    /// A document whose state is stale (its goods left another way) is put right before the file is begun, not in its snapshot: nobody
    /// else at the location waits for the file, and the file does not show the document as open.
    /// </summary>
    [Theory]
    [InlineData("siparisler", "/api/orders")]
    [InlineData("raflama-listeleri", "/api/putaway")]
    [InlineData("raflama-satirlari", "/api/putaway")]
    public async Task A_colleague_does_not_wait_for_a_file_that_found_a_stale_state(string key, string url)
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var fresh = new[] { await OpenAsync(world, key), await OpenAsync(world, key) };
        var stale = await OpenAsync(world, key);
        await stale.EmptyAsync();

        var open = 0;
        var rows = await ReadAsync(world, key, 1, async () =>
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            limit.CancelAfter(TimeSpan.FromSeconds(8)); // a wait would last as long as the file
            using var answer = await world.Admin.GetAsync($"{url}?branchId={world.Branch.Id}", limit.Token);
            Assert.Equal(System.Net.HttpStatusCode.OK, answer.StatusCode);
            open = System.Text.Json.JsonDocument.Parse(await answer.Content.ReadAsStringAsync(Ct)).RootElement.GetProperty("total").GetInt32();
        });

        Assert.Equal(2, open);
        Assert.Equal(fresh.Select(f => f.Code).Order(), rows.Select(r => (string)r[0]!).Order());
    }

    /// <summary>A colleague puts the state right after the file's snapshot has begun: the file has nothing to write, so nothing to conflict with (error 3960).</summary>
    [Theory]
    [InlineData("siparisler", "/api/orders")]
    [InlineData("raflama-listeleri", "/api/putaway")]
    [InlineData("raflama-satirlari", "/api/putaway")]
    public async Task A_state_somebody_else_puts_right_meanwhile_does_not_fail_the_file(string key, string url)
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var stale = await OpenAsync(world, key);

        var rows = await AsUser.RunAsync(factory, world.AdminId, async s => await s.GetRequiredService<InventoryExportSnapshot>().ReadAsync(
            async () =>
            {
                await stale.EmptyAsync();
                var (source, context) = Source(world, s, key);
                _ = await s.GetRequiredService<InventoryDbContext>().Bins.CountAsync(Ct); // the snapshot begins with its first read
                (await world.Admin.GetAsync($"{url}?branchId={world.Branch.Id}", Ct)).Dispose();
                return await source.ReadPageAsync(context, 0, 100, Ct);
            },
            Ct));

        Assert.Equal(stale.Code, Assert.Single(rows)[0]); // as it stood when the file was begun
    }

    /// <summary>An open document of the list, and how its goods leave without the list hearing of it.</summary>
    private static async Task<(string Code, Func<Task> EmptyAsync)> OpenAsync(StockWorld world, string key)
    {
        var product = (await world.BearingAsync()).Id;
        if (key == "siparisler")
        {
            await world.ReceiveAsync(product, "A-01", 1);
            var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
            var order = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product, 1)))).Order.Header;
            var document = new DocumentRef(DocumentKind.CustomerOrder, order.Id);
            return (order.Code, () => world.PostedAsync(new PostingRequest(
                MovementKind.Deliver, [new PostingLine(product, 1, From: new StockSource(world.Branch.Id, Document: document))], PartyId: customer.Id, Document: document)));
        }

        await world.ReceiveIntoIncomingAsync(product, 1);
        var list = await world.Admin.OpenedAsync(PutawayTestData.Open(world));
        return (list.Header.Code, () => world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product, 1, world.Incoming())])));
    }

    /// <summary>Teslim fişleri and Gidecekler page their documents inside one read, through this helper.</summary>
    [Fact]
    public async Task The_lists_with_a_row_for_each_product_are_read_in_one_snapshot()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 50);
        async Task PickAsync()
        {
            var list = await world.Admin.PickListOpenedAsync((await world.OrderedAsync((product, 1))).Header.Id);
            await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, world.Bin("A-01").Id, 1));
        }

        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        Task SellAsync() => world.Admin.OperatedAsync("/stock/sales", new StockOperationRequest(StockOperationTestData.NewKey(), [new OperationLine(product, 1)], world.Branch.Id, customer.Id));
        await SellAsync();
        await PickAsync();

        async Task<int> SlipsAsync(IServiceProvider services, int skip, int take) => InventoryExport.Checked(
            await services.GetRequiredService<DeliveryNoteService>().WithLinesAsync(new DeliveryNoteFilter(world.Branch.Id), skip, take, Ct)).Count;
        async Task<int> WaitingAsync(IServiceProvider services, int skip, int take) => InventoryExport.Checked(
            await services.GetRequiredService<CustomerOrderService>().OutgoingAsync(world.Branch.Id, null, false, null, skip, take, Ct)).Items.Count;

        foreach (var (key, read, change) in new (string, Func<IServiceProvider, int, int, Task<int>>, Func<Task>)[]
            { ("teslim-fisleri", SlipsAsync, SellAsync), ("gidecekler", WaitingAsync, PickAsync) })
        {
            var counts = new List<int>();
            await AsUser.RunAsync(factory, world.AdminId, async s => await s.GetRequiredService<InventoryExportSnapshot>().EveryPageAsync(
                async (_, take) =>
                {
                    counts.Add(await read(s, 0, take));
                    if (counts.Count > 1)
                    {
                        return (0, []);
                    }

                    await change();
                    return (take, []); // a full page: the export goes on
                },
                Ct));

            Assert.Equal([1, 1], counts);
            Assert.Equal(2, (await ReadAsync(world, key, 100)).Count);
        }
    }

    private static (IExportSource Source, ExportContext Context) Source(StockWorld world, IServiceProvider services, string key) => (
        services.GetServices<IExportSource>().Single(x => x.Key == key),
        new ExportContext(services.GetRequiredService<IImportPermissions>(), new Dictionary<string, string> { ["branchId"] = world.Branch.Id.ToString() }));

    /// <summary>Reads as the engine does, with <paramref name="betweenPages"/> after the first page.</summary>
    private async Task<List<IReadOnlyList<object?>>> ReadAsync(StockWorld world, string key, int take, Func<Task>? betweenPages = null) =>
        await AsUser.RunAsync(factory, world.AdminId, async s =>
        {
            var (source, context) = Source(world, s, key);
            var rows = new List<IReadOnlyList<object?>>();
            IReadOnlyList<IReadOnlyList<object?>> page;
            do
            {
                page = await source.ReadPageAsync(context, rows.Count, take, Ct);
                if (rows.Count == 0 && betweenPages is not null)
                {
                    await betweenPages();
                }

                rows.AddRange(page);
            }
            while (page.Count == take);

            return rows;
        });
}
