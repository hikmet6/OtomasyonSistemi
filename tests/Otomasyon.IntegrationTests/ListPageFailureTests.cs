using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Pages.Counts;
using Otomasyon.Web.Ui.Pages.Movements;
using Otomasyon.Web.Ui.Pages.Orders;
using Otomasyon.Web.Ui.Pages.Picking;
using Otomasyon.Web.Ui.Pages.Putaway;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Reports;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The pages that keep their list themselves, without LivePagedList: what a read that failed leaves on the screen
/// (SOLID-10, E-bug-7). LivePagedListScreenTests has the others.
/// </summary>
public sealed class ListPageFailureTests
{
    private const int All = 260;
    private const string Refused = "Bağlantı yok.";

    private static readonly Guid Shop = Guid.NewGuid();

    /// <summary>What a failed "Daha fazla göster" said goes with the next good one: the rows are there.</summary>
    [Theory]
    [InlineData(nameof(OrdersPage), false)]
    [InlineData(nameof(CountsPage), false)]
    [InlineData(nameof(PickListsPage), false)]
    [InlineData(nameof(PickListsPage), true)]
    [InlineData(nameof(PutawayListsPage), false)]
    [InlineData(nameof(PutawayListsPage), true)]
    [InlineData(nameof(MovementDetailDialog), false)]
    public async Task A_good_daha_fazla_takes_the_old_error_away(string page, bool detailed)
    {
        await using var place = new Place();
        await place.OpenAsync(page);
        if (detailed)
        {
            await place.Screen.RunAsync(() => place.Screen.Parts<ListModeSwitch>().Single().DetailedChanged.InvokeAsync(true));
        }

        var first = place.Asked;
        place.ListFails = true;
        await place.MoreAsync();
        Assert.Contains(Refused, await place.HtmlAsync(), StringComparison.Ordinal);

        place.ListFails = false;
        await place.MoreAsync();
        Assert.Equal(first + 2, place.Asked);
        Assert.DoesNotContain(Refused, await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>The counts on the chips are read beside the list: when only they fail, the last ones stand, as on Mal Kabul.</summary>
    [Theory]
    [InlineData(nameof(OrdersPage), "")]
    [InlineData(nameof(CountsPage), "")]
    [InlineData(nameof(CountsPage), "?sekme=gorev")]
    public async Task Counts_that_could_not_be_read_again_stay_on_the_chips(string page, string address)
    {
        await using var place = new Place(address);
        await place.OpenAsync(page);
        Assert.Contains("Açık (7)", await place.HtmlAsync(), StringComparison.Ordinal);

        place.SummaryFails = true;
        var before = place.Summaries;
        await place.Screen.RunAsync(() => place.Screen.Parts<MudSelect<Guid?>>().First().ValueChanged.InvokeAsync(Shop));

        Assert.Equal(before + 1, place.Summaries);
        Assert.Contains("Açık (7)", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    private sealed class Place : IAsyncDisposable
    {
        private HtmlRootComponent root;

        public Place(string address = "") => Screen = ComponentRenderer.CreateFor([PutawayPermissions.View], services =>
        {
            services.AddSingleton<NavigationManager>(new OpenedAt(address));
            services.AddSupplyValueFromQueryProvider();
            services.AddSingleton<ILiveTransport>(new FakeLiveTransport());
            services.AddSingleton(Fake.Of<IOrdersClient>((name, args) => name == nameof(IOrdersClient.GetSummaryAsync)
                ? Summary(new OrderSummary(7, 0))
                : List(((OrderListQuery)args[0]!).Skip, rows => new OrderList(All, [.. rows.Select(i => new OrderListItem(
                    Guid.NewGuid(), $"MS-{i}", default, default, Shop, "MGZ", Guid.Empty, "C-1", "Yılmaz", default, null, false, true, 1, null))]))));
            services.AddSingleton(Fake.Of<ICountsClient>((name, args) => name == nameof(ICountsClient.GetSummaryAsync)
                ? Summary(new CountSummary(7, 0, 0))
                : name == nameof(ICountsClient.GetTasksAsync) ? Task.FromResult<object>(ApiResult<CountTaskList>.Failed([Refused]))
                : List(((CountListQuery)args[0]!).Skip, rows => new CountList(All, [.. rows.Select(i => new CountListItem(
                    Guid.NewGuid(), $"SY-{i}", Shop, "MGZ", Guid.Empty, "AA01", CountStatus.Counting, default, null, null, 1, false, null))]))));
            services.AddSingleton(Fake.Of<IPickingClient>((name, args) => name == nameof(IPickingClient.ListLinesAsync)
                ? List(((PickListQuery)args[0]!).Skip, rows => new PickListLinePage(All, []))
                : List(((PickListQuery)args[0]!).Skip, rows => new PickListPage(All, [.. rows.Select(i => new PickListItem(
                    Guid.NewGuid(), $"TL-{i}", Shop, "MGZ", DocumentRef.None, "MS-1", "Yılmaz", null, default, default, null, true, null, null, null, 1, 1, 0, 1, null))]))));
            services.AddSingleton(Fake.Of<IPutawayClient>((name, args) => name == nameof(IPutawayClient.GetSummaryAsync)
                ? Summary(new PutawaySummary(0))
                : name == nameof(IPutawayClient.ListLinesAsync)
                ? List(((PutawayListQuery)args[0]!).Skip, rows => new PutawayLinePage(All, []))
                : List(((PutawayListQuery)args[0]!).Skip, rows => new PutawayListPage(All, [.. rows.Select(i => new PutawayListItem(
                    Guid.NewGuid(), $"RL-{i}", Shop, "MGZ", DocumentRef.None, default, null, true, null, null, null, 1, 1, 0, 1, null))]))));
            services.AddSingleton(Fake.Of<IReportsClient>((_, args) => List((int)args[1]!, rows => new MovementDetail(
                new MovementRow(Guid.Empty, default, (int)MovementKind.Move, "Taşıma", null, null, null, null, null, null, null, 0, Guid.Empty, "Taşıma", null, Shop, "MGZ", All, "6205", null, null),
                [.. rows.Select(i => new MovementLineRow(Guid.Empty, i, default, (int)MovementKind.Move, "Taşıma", null, null, null, null, null, null, 0, Guid.Empty, "Taşıma", null, Shop, "MGZ",
                    Guid.Empty, $"RLM-{i}", "6205", 1, "Adet", null, null, "1 Adet", null, "AA01", null, "AA02", null, null, null, null, null))], All, CanReverse: false))));
            services.AddSingleton(Fake.Of<IInventoryClient>((_, _) => Task.FromResult<object>(
                ApiResult<IReadOnlyList<BinBranchSummary>>.Success([new(Shop, "MGZ", "Mağaza", true, 1, 1)]))));
            services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["Cihaz yok."]))));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
        });

        public ComponentRenderer Screen { get; }

        public bool ListFails { get; set; }

        public bool SummaryFails { get; set; }

        /// <summary>How often a list was asked for.</summary>
        public int Asked { get; private set; }

        /// <summary>How often the counts were asked for.</summary>
        public int Summaries { get; private set; }

        public async Task OpenAsync(string page)
        {
            root = page switch
            {
                nameof(OrdersPage) => await Screen.ShowAsync<OrdersPage>([]),
                nameof(CountsPage) => await Screen.ShowAsync<CountsPage>([]),
                nameof(PickListsPage) => await Screen.ShowAsync<PickListsPage>([]),
                nameof(PutawayListsPage) => await Screen.ShowAsync<PutawayListsPage>([]),
                _ => await Screen.ShowAsync<MudDialogProvider>([]),
            };
            if (page == nameof(MovementDetailDialog))
            {
                await Screen.RunAsync(() => Screen.Service<IDialogService>().ShowAsync<MovementDetailDialog>(
                    "Hareket", new DialogParameters { [nameof(MovementDetailDialog.MovementId)] = Guid.Empty }));
            }
        }

        public Task MoreAsync() => Screen.RunAsync(() => Screen.Parts<MudButton>().Single(b => b.Class is "search-more mt-1" or "mt-1").OnClick.InvokeAsync(new()));

        public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

        private Task<object> List<T>(int skip, Func<IEnumerable<int>, T> page)
        {
            Asked++;
            return Task.FromResult<object>(ListFails ? ApiResult<T>.Failed([Refused]) : ApiResult<T>.Success(page(Enumerable.Range(skip, Math.Min(50, All - skip)))));
        }

        private Task<object> Summary<T>(T counts)
        {
            Summaries++;
            return Task.FromResult<object>(SummaryFails ? ApiResult<T>.Failed([Refused]) : ApiResult<T>.Success(counts));
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }

    private sealed class OpenedAt : NavigationManager
    {
        public OpenedAt(string address) => Initialize("https://localhost/", "https://localhost/" + address);
    }
}
