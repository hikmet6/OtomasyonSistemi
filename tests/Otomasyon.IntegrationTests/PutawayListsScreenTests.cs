using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Pages.Putaway;
using Otomasyon.Web.Ui.Reports;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>Raflama Listeleri past its first page: "Liste değişti · Yenile" is said when a list shown changed, not for every movement of stock.</summary>
public sealed class PutawayListsScreenTests
{
    private const int Lists = 260;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Stock_that_moves_beside_the_lists_changes_none_of_them(bool detailed)
    {
        await using var depot = new Depot();
        await depot.OpenAsync(detailed, pages: 5);

        depot.Waiting = 7;
        await depot.SignalAsync(LiveTopic.Stock);

        Assert.False(depot.SaysChanged);
        Assert.Equal(250, depot.Shown(detailed));
        Assert.Contains("Gelenler'de raflanacak 7 ürün var.", await depot.HtmlAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, 0, LiveTopic.Stock)]
    [InlineData(false, 240, LiveTopic.Stock)]
    [InlineData(true, 240, LiveTopic.Putaway)]
    public async Task A_changed_list_that_is_shown_is_said_wherever_it_stands(bool detailed, int which, LiveTopic topic)
    {
        await using var depot = new Depot();
        await depot.OpenAsync(detailed, pages: 5);

        depot.Remaining[which] = 1;
        await depot.SignalAsync(topic);
        Assert.True(depot.SaysChanged);

        await depot.Screen.ClickAsync(LiveTexts.Refresh);
        Assert.Equal((false, 50), (depot.SaysChanged, depot.Shown(detailed)));
    }

    [Fact]
    public async Task A_new_list_is_said()
    {
        await using var depot = new Depot();
        await depot.OpenAsync(detailed: false, pages: 2);

        depot.Remaining.Add(3);
        await depot.SignalAsync(LiveTopic.Putaway);

        Assert.True(depot.SaysChanged);
    }

    /// <summary>An answer that did not come says nothing of the lists; the next signal asks again.</summary>
    [Fact]
    public async Task A_failed_look_says_nothing_and_the_next_one_does()
    {
        await using var depot = new Depot();
        await depot.OpenAsync(detailed: false, pages: 2);

        (depot.Remaining[60], depot.Fails) = (1, true);
        await depot.SignalAsync(LiveTopic.Putaway);
        Assert.False(depot.SaysChanged);
        Assert.DoesNotContain("Bağlantı yok.", await depot.HtmlAsync(), StringComparison.Ordinal);

        depot.Fails = false;
        await depot.SignalAsync(LiveTopic.Stock);
        Assert.True(depot.SaysChanged);
    }

    /// <summary>"Daha fazla" pressed while the page looks keeps its rows, and the page looks once more.</summary>
    [Fact]
    public async Task Daha_fazla_during_the_look_is_not_lost()
    {
        await using var depot = new Depot();
        await depot.OpenAsync(detailed: false, pages: 2);

        var answer = new TaskCompletionSource();
        depot.Holds = answer.Task;
        var looked = depot.SignalAsync(LiveTopic.Stock);
        await depot.UntilAsync(() => depot.Held > 0);
        depot.Holds = Task.CompletedTask;
        await depot.MoreAsync();
        depot.Remaining[120] = 1;
        answer.SetResult();
        await looked;
        await depot.UntilAsync(() => depot.SaysChanged);

        Assert.Equal(150, depot.Shown(detailed: false));
    }

    private sealed class Depot : IAsyncDisposable
    {
        private readonly FakeLiveTransport live = new();
        private readonly List<Guid> ids = [.. Enumerable.Range(0, Lists + 1).Select(_ => Guid.NewGuid())];
        private Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent root;

        public Depot() => Screen = ComponentRenderer.CreateFor([PutawayPermissions.View], services =>
        {
            services.AddSingleton<ILiveTransport>(live);
            services.AddSingleton(Fake.Of<IPutawayClient>((name, args) => name == nameof(IPutawayClient.GetSummaryAsync)
                ? Task.FromResult<object>(ApiResult<PutawaySummary>.Success(new(Waiting)))
                : PageAsync((PutawayListQuery)args[0]!, name == nameof(IPutawayClient.ListLinesAsync))));
            services.AddSingleton(Fake.Of<IInventoryClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<BinBranchSummary>>.Success([]))));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["Cihaz yok."]))));
            services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
        });

        public ComponentRenderer Screen { get; }

        /// <summary>What is left of each list, in the order the page shows them.</summary>
        public List<decimal> Remaining { get; } = [.. Enumerable.Repeat(10m, Lists)];

        public int Waiting { get; set; } = 2;

        public bool Fails { get; set; }

        /// <summary>The lists are answered once this is done.</summary>
        public Task Holds { get; set; } = Task.CompletedTask;

        public int Held { get; private set; }

        private int Answered { get; set; }

        public bool SaysChanged => Screen.Parts<LiveStaleBar>().Single().Visible;

        public int Shown(bool detailed) => detailed ? Screen.Parts<MudTable<PutawayLineRow>>().Single().Items!.Count() : Screen.Parts<MudTable<PutawayListItem>>().Single().Items!.Count();

        public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

        public async Task OpenAsync(bool detailed, int pages)
        {
            root = await Screen.ShowAsync<PutawayListsPage>([]);
            await Screen.RunAsync(() => Screen.Parts<ListModeSwitch>().Single().DetailedChanged.InvokeAsync(detailed));
            for (var page = 1; page < pages; page++)
            {
                await MoreAsync();
            }
        }

        public Task MoreAsync() => Screen.RunAsync(() => Screen.Parts<MudButton>().Single(b => b.Class?.Contains("search-more", StringComparison.Ordinal) == true).OnClick.InvokeAsync(new()));

        /// <summary>Something happened elsewhere; done once the page has looked and drawn.</summary>
        public async Task SignalAsync(LiveTopic topic)
        {
            var before = Answered;
            live.Send(new LiveSignal(topic, [Guid.NewGuid()], [], [Guid.NewGuid()], Guid.NewGuid()));
            await UntilAsync(() => Answered > before);
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        public async Task UntilAsync(Func<bool> done)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            limit.CancelAfter(TimeSpan.FromSeconds(20));
            while (!done())
            {
                await Task.Delay(20, limit.Token);
            }
        }

        private async Task<object> PageAsync(PutawayListQuery query, bool detailed)
        {
            // The server refuses more than 200 rows at once.
            Assert.InRange(query.Take, 1, 200);
            var hold = Holds;
            if (!hold.IsCompleted)
            {
                Held++;
                await hold;
            }

            var rows = Enumerable.Range(query.Skip, Math.Max(0, Math.Min(query.Take, Remaining.Count - query.Skip))).ToList();
            object page = (Fails, detailed) switch
            {
                (true, true) => ApiResult<PutawayLinePage>.Failed(["Bağlantı yok."]),
                (true, false) => ApiResult<PutawayListPage>.Failed(["Bağlantı yok."]),
                (false, true) => ApiResult<PutawayLinePage>.Success(new(Remaining.Count, [.. rows.Select(Line)])),
                _ => ApiResult<PutawayListPage>.Success(new(Remaining.Count, [.. rows.Select(List)])),
            };
            Answered++;
            return page;
        }

        private PutawayListItem List(int i) => new(
            ids[i], $"RL-{i:000000}", Guid.Empty, "DEPO", DocumentRef.None, DateTimeOffset.UnixEpoch, "Ayşe", true, null, null, null, 1, 10, 10 - Remaining[i], Remaining[i], null);

        private PutawayLineRow Line(int i) => new(
            ids[i], $"RL-{i:000000}", Guid.Empty, "DEPO", true, DateTimeOffset.UnixEpoch, ids[i], "RLM-1", "6205", "Kutulu", 10, 10 - Remaining[i], Remaining[i], "AA01");

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
