using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.SharedKernel;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Pages.Counts;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Bulunamayanlar (T2-05, K14): a row for every "Bulunamadı", also one that was taken back, with the quantities of that moment
/// and what the count found; by location, day, card, shelf and state; for the holder of the difference report's permission.
/// </summary>
public sealed class MissingReportTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<MissingList> ReportAsync(HttpClient client, string query) =>
        (await client.GetFromJsonAsync<MissingList>("/api/counts/missing" + query, Ct))!;

    [Fact]
    public async Task A_mark_is_reported_with_its_quantities_its_order_and_what_the_count_found()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 10, condition: world.Boxed);
        var list = await world.ListedAsync((product.Id, 7));
        var line = list.Lines.Single();
        await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(line.Id, world.Bin("AA01").Id, 2));
        await world.Admin.MarkedMissingAsync(list.Header.Id, line, world.Bin("AA01").Id);
        var at = $"?branchId={world.Branch.Id}";

        var open = Assert.Single((await ReportAsync(world.Admin, at)).Items);

        Assert.Equal((world.Branch.Code, "AA01", product.InternalCode, line.BrandName, "Kutulu", line.BaseUnitName),
            (open.BranchCode, open.BinCode, open.InternalCode, open.BrandName, open.ConditionName, open.BaseUnitName));
        Assert.Equal((true, 5m, 2m, 8m), (open.IsShort, open.Missing, open.Picked, open.System));
        Assert.Equal((list.Header.SourceDocument, list.Header.SourceCode, list.Header.Id, list.Header.Code), (open.SourceDocument, open.SourceCode, open.ListId, open.ListCode));
        Assert.NotNull(open.ByName);
        Assert.Equal((ShelfMissState.Open, null, null, null, null), (open.State, open.CountId, open.CountCode, open.Counted, open.CountSystem));

        var (count, _) = await world.CountedAndApprovedAsync("AA01", CountTestData.Pile(product.Id, 3, world.Boxed));

        var counted = Assert.Single((await ReportAsync(world.Admin, at)).Items);
        Assert.Equal((ShelfMissState.Counted, count.Header.Id, count.Header.Code, 3m, 8m), (counted.State, counted.CountId, counted.CountCode, counted.Counted, counted.CountSystem));
        Assert.Equal((5m, 2m, 8m), (counted.Missing, counted.Picked, counted.System)); // the mark's own, as they were
    }

    [Fact]
    public async Task Every_end_of_a_mark_has_its_state_and_the_filters_narrow_the_report()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02", "AA03", "AA04");
        var products = new List<Guid>();
        async Task<(PickListDetail List, ShelfMissInfo Miss)> MarkAsync(string bin)
        {
            var product = await world.GreaseAsync();
            products.Add(product.Id);
            await world.ReceiveAsync(product.Id, bin, 4);
            var list = await world.ListedAsync((product.Id, 4));
            var marked = await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], world.Bin(bin).Id);
            return (marked, marked.Lines[0].Misses[0]);
        }

        await MarkAsync("AA01");
        var taken = await MarkAsync("AA02");
        await world.Admin.WithdrawnMissAsync(taken.List.Header.Id, taken.Miss.Id);
        await MarkAsync("AA03");
        await world.InventoryAsync(async db =>
        {
            // The goods left since; an inactive shelf keeps its mark (K6).
            await db.CountTasks.Where(t => t.BinId == world.Bin("AA03").Id).ExecuteUpdateAsync(
                set => set.SetProperty(t => t.ClosedAt, DateTimeOffset.UtcNow).SetProperty(t => t.CloseKind, CountTaskCloseKind.BinClosed), Ct);
            return 0;
        });
        await MarkAsync("AA04");
        await world.CountedAndApprovedAsync("AA04", CountTestData.Pile(products[3], 4)); // it was there after all

        var at = $"?branchId={world.Branch.Id}";
        var all = await ReportAsync(world.Admin, at);
        Assert.Equal(
            [("AA04", ShelfMissState.Counted), ("AA03", ShelfMissState.BinClosed), ("AA02", ShelfMissState.Withdrawn), ("AA01", ShelfMissState.Open)],
            all.Items.Select(r => (r.BinCode, r.State)));
        Assert.Equal((4m, 4m), (all.Items[0].Counted!.Value, all.Items[0].CountSystem!.Value));
        Assert.All(all.Items.Skip(1), r => Assert.Null(r.Counted));

        async Task<IEnumerable<string>> BinsAsync(string filter) => (await ReportAsync(world.Admin, at + filter)).Items.Select(r => r.BinCode);
        foreach (var row in all.Items)
        {
            Assert.Equal([row.BinCode], await BinsAsync("&state=" + MissingQuery.StateName(row.State)));
        }

        Assert.Equal(["AA02"], await BinsAsync($"&productId={products[1]}"));
        Assert.Equal(["AA03"], await BinsAsync($"&binId={world.Bin("AA03").Id}"));
        Assert.Equal(["AA03", "AA02"], await BinsAsync("&skip=1&take=2"));
        static string Day(int days) => IstanbulDate.Today(TimeProvider.System).AddDays(days).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(4, (await ReportAsync(world.Admin, at + $"&from={Day(0)}&to={Day(0)}")).Total);
        Assert.Equal(0, (await ReportAsync(world.Admin, at + $"&from={Day(1)}")).Total);
        Assert.Equal(0, (await ReportAsync(world.Admin, at + $"&to={Day(-1)}")).Total);

        // 21:30 in UTC is half past midnight in Istanbul: the mark belongs to the next day (E-5).
        await world.InventoryAsync(db => db.ShelfMisses.Where(m => m.ProductId == products[0]).ExecuteUpdateAsync(
            set => set.SetProperty(m => m.CreatedAt, new DateTimeOffset(2026, 3, 10, 21, 30, 0, TimeSpan.Zero)), Ct));
        Assert.Equal(["AA01"], await BinsAsync("&from=2026-03-11&to=2026-03-11"));
        Assert.Empty(await BinsAsync("&from=2026-03-10&to=2026-03-10"));

        foreach (var (query, field) in new[] { ("&state=belki", "state"), ($"&from={Day(1)}&to={Day(0)}", "to"), ("&take=0", "take"), ("&skip=-1", "skip") })
        {
            using var refused = await world.Admin.GetAsync("/api/counts/missing" + at + query, Ct);
            Assert.Equal(field, (await StockOperationTestData.FieldErrorAsync(refused)).Field);
        }
    }

    /// <summary>The marks are those of the company that asks (E-6); its index begins with it.</summary>
    [Fact]
    public async Task A_mark_of_another_company_is_not_reported()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        await world.ReceiveAsync(grease.Id, "AA01", 3);
        var list = await world.ListedAsync((grease.Id, 1));
        await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], world.Bin("AA01").Id);
        await world.InventoryAsync(db => db.ShelfMisses.Where(m => m.ProductId == grease.Id).ExecuteUpdateAsync(set => set.SetProperty(m => m.CompanyId, Guid.NewGuid()), Ct));

        Assert.Equal(0, (await ReportAsync(world.Admin, $"?branchId={world.Branch.Id}")).Total);
    }

    /// <summary>A date no calendar of the business has is refused on its box, not answered with a server error (E-3); both reports.</summary>
    [Theory]
    [InlineData("counts/missing")]
    [InlineData("counts/differences")]
    [InlineData("excel/exports/bulunamayanlar")]
    [InlineData("excel/exports/sayim-farklari")]
    public async Task A_date_out_of_range_is_refused_on_its_field(string report)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        foreach (var (field, day) in new[] { ("to", "9999-12-31"), ("from", "9999-12-31"), ("from", "0001-01-01"), ("to", "0001-01-01"), ("to", "2101-01-01"), ("from", "1999-12-31") })
        {
            using var refused = await admin.GetAsync($"/api/{report}?{field}={day}", Ct);
            Assert.True(refused.StatusCode == HttpStatusCode.BadRequest, $"{field}={day}: {refused.StatusCode}");
            var error = await StockOperationTestData.FieldErrorAsync(refused);
            Assert.Equal((field, "Tarih 01.01.2000 ile 31.12.2100 arasında olmalı."), (error.Field, error.Message));
        }

        using var edges = await admin.GetAsync($"/api/{report}?from=2000-01-01&to=2100-12-31", Ct);
        Assert.Equal(HttpStatusCode.OK, edges.StatusCode);
    }

    /// <summary>A mark taken back while others keep the task open stays "Geri alındı" when the shelf is counted.</summary>
    [Fact]
    public async Task A_mark_taken_back_is_not_answered_by_the_count_of_the_others()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var (one, two) = (await world.GreaseAsync(), await world.GreaseAsync());
        await world.ReceiveAsync(one.Id, "AA01", 4);
        await world.ReceiveAsync(two.Id, "AA01", 4);
        var list = await world.ListedAsync((one.Id, 1), (two.Id, 2));
        var first = list.Lines.Single(l => l.ProductId == one.Id);
        await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines.Single(l => l.ProductId == two.Id), world.Bin("AA01").Id);
        var marked = await world.Admin.MarkedMissingAsync(list.Header.Id, first, world.Bin("AA01").Id);
        await world.Admin.WithdrawnMissAsync(list.Header.Id, marked.Lines.Single(l => l.Id == first.Id).Misses[0].Id);
        await world.CountedAndApprovedAsync("AA01", CountTestData.Pile(one.Id, 4)); // the other one is gone: counted 0

        var rows = (await ReportAsync(world.Admin, $"?branchId={world.Branch.Id}")).Items.ToDictionary(r => r.ProductId);
        Assert.Equal((ShelfMissState.Withdrawn, null, null), (rows[one.Id].State, rows[one.Id].CountCode, rows[one.Id].Counted));
        Assert.Equal((ShelfMissState.Counted, 0m, 4m), (rows[two.Id].State, rows[two.Id].Counted!.Value, rows[two.Id].CountSystem!.Value));
    }

    [Fact]
    public async Task Only_the_holder_of_the_difference_permission_reads_it_and_only_for_the_locations_it_sees()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var other = await StockWorld.CreateAsync(factory, true, "BB01");
        var grease = await world.GreaseAsync();
        foreach (var (at, bin) in new[] { (world, "AA01"), (other, "BB01") })
        {
            await at.ReceiveAsync(grease.Id, bin, 3);
            var list = await at.ListedAsync((grease.Id, 1));
            await at.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], at.Bin(bin).Id);
        }

        var reader = await world.OperatorAsync([InventoryPermissions.CountsDifferences], BranchAccessLevel.View);
        var counter = await world.OperatorAsync(CountTestData.Counter);

        var seen = await ReportAsync(reader, $"?productId={grease.Id}");
        using var theirs = await reader.GetAsync($"/api/counts/missing?branchId={other.Branch.Id}", Ct);
        using var refused = await counter.GetAsync("/api/counts/missing", Ct);

        Assert.Equal([world.Branch.Code], seen.Items.Select(r => r.BranchCode));
        Assert.Equal(HttpStatusCode.Forbidden, theirs.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }

    [Fact]
    public async Task A_page_of_ten_marks_takes_as_many_queries_as_a_page_of_two()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        await world.ReceiveAsync(grease.Id, "AA01", 50);
        for (var i = 0; i < 10; i++)
        {
            var list = await world.ListedAsync((grease.Id, 1));
            await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], world.Bin("AA01").Id);
        }

        async Task<int> CommandsAsync(int take)
        {
            using var counter = new CommandCounter(factory, "InventoryDbContext");
            Assert.Equal(take, (await ReportAsync(world.Admin, $"?branchId={world.Branch.Id}&take={take}")).Items.Count);
            return counter.Count;
        }

        Assert.Equal(await CommandsAsync(2), await CommandsAsync(10));
    }

    /// <summary>The page: what a row says, that a filter goes to the API and to the file, and that the state is a filter of its own.</summary>
    [Fact]
    public async Task The_page_shows_a_mark_with_its_count_and_sends_its_filters()
    {
        var asked = new List<MissingQuery>();
        var row = new MissingRow(Guid.NewGuid(), new DateTimeOffset(2026, 12, 28, 6, 5, 0, TimeSpan.Zero), "DEPO", "AA01", Guid.NewGuid(), "RLM-1", "6205 ZZ", "SKF", "Kutulu", "Adet",
            true, 5, 2, 8, new DocumentRef(DocumentKind.CustomerOrder, Guid.NewGuid()), "MS-000042", Guid.NewGuid(), "TL-000007", "Ayşe", ShelfMissState.Counted, Guid.NewGuid(), "SAY-000012", 3, 8);
        var transfer = new DocumentRef(DocumentKind.Transfer, Guid.NewGuid());
        await using var screen = ComponentRenderer.CreateFor([InventoryPermissions.CountsDifferences, InventoryPermissions.CountsView, InventoryPermissions.BinsExport, TransferPermissions.View], services =>
        {
            services.AddSingleton<ILiveTransport>(new FakeLiveTransport());
            services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<ICountsClient>((name, args) =>
            {
                Assert.Equal(nameof(ICountsClient.GetMissingAsync), name);
                asked.Add((MissingQuery)args[0]!);
                return Task.FromResult<object>(ApiResult<MissingList>.Success(new(2, [row, row with { SourceDocument = transfer, SourceCode = "TR-000004", State = ShelfMissState.Open, IsShort = false, CountId = null, CountCode = null, Counted = null, CountSystem = null }])));
            }));
            services.AddSingleton(Fake.Of<IInventoryClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<BinBranchSummary>>.Success([]))));
            services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["Aygıt yok."]))));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((name, _) => throw new NotSupportedException(name)));
        });
        var html = await screen.HtmlAsync(await screen.ShowAsync<MissingPage>([]));

        Assert.All(["Sonuç", "28.12.2026 09:05", "AA01", "DEPO", "6205 ZZ", "SKF", "Eksik", "Bulunamadı", "MS-000042", "TL-000007", "Ayşe", "Sayıldı", "SAY-000012", "Sayım bekliyor"],
            text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Contains($"/sayim/{row.CountId}", html, StringComparison.Ordinal);
        Assert.DoesNotContain("/siparisler/", html, StringComparison.Ordinal); // no right to open the order
        Assert.Contains($"/transferler/{transfer.Id}", html, StringComparison.Ordinal);

        await screen.RunAsync(() => screen.Parts<MudSelect<ShelfMissState?>>().Single().ValueChanged.InvokeAsync(ShelfMissState.Open));
        Assert.Equal([null, ShelfMissState.Open], asked.Select(q => q.State));
        Assert.EndsWith("&state=open", asked[1].ToQueryString(), StringComparison.Ordinal);
        Assert.Contains("state=open", screen.Parts<ExcelExportButton>().Single().Query!(), StringComparison.Ordinal);
    }
}
