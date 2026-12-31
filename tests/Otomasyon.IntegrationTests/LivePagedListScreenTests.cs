using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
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
using Otomasyon.Web.Ui.Pages.Counts;
using Otomasyon.Web.Ui.Pages.Deliveries;
using Otomasyon.Web.Ui.Pages.Receiving;
using Otomasyon.Web.Ui.Pages.Stock;
using Otomasyon.Web.Ui.Pages.Transfers;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The pages that show a list by pages and follow the live signals (issue 17, K12), drawn whole: what a filter, "Daha fazla
/// göster", a signal and a failed read leave on the screen. The rule is the same on every one of them, but for the old error
/// after "Daha fazla göster". How a page asks is its own.
/// </summary>
public sealed class LivePagedListScreenTests
{
    private const int All = 260;
    private const string Refused = "Bağlantı yok.";

    private static readonly Guid Shop = Guid.NewGuid();
    private static readonly Guid Depot = Guid.NewGuid();

    public static TheoryData<string> Pages =>
    [
        nameof(DeliveryNotesPage), nameof(DiscrepanciesPage), nameof(CountDifferencesPage), nameof(MissingPage),
        nameof(DistributionListsPage), nameof(OutgoingTransfers), nameof(TransfersPage), nameof(MinMaxPage),
    ];

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task The_first_page_is_shown_and_daha_fazla_adds_the_next(string page)
    {
        await using var place = Place.Of(page);
        await place.OpenAsync();
        Assert.Equal((place.PageSize, false, false, 1), (place.Shown, place.Loading, place.SaysChanged, place.Reads));
        var html = await place.HtmlAsync();
        Assert.Contains("ilk-0", html, StringComparison.Ordinal);
        Assert.Contains($"Daha fazla göster ({place.PageSize} / {All})", html, StringComparison.Ordinal);

        while (place.Shown < All)
        {
            await place.MoreAsync();
        }

        html = await place.HtmlAsync();
        Assert.Contains($"ilk-{All - 1}", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Daha fazla göster", html, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task An_answer_overtaken_by_a_newer_filter_is_dropped(string page)
    {
        await using var place = Place.Of(page);
        await place.OpenAsync();
        var late = place.Hold();
        place.Mark = "eski";
        var first = place.FilterAsync(Shop);
        await place.UntilAsync(() => place.Reads == 2);
        Assert.True(place.Loading);

        place.Release();
        place.Mark = "yeni";
        await place.FilterAsync(Depot);
        late.SetResult();
        await first;

        Assert.False(place.Loading);
        await place.ShowsAsync("yeni-0", not: "eski-0");
    }

    /// <summary>"Daha fazla göster" is overtaken too: its rows belong to the filter before.</summary>
    [Theory]
    [MemberData(nameof(Pages))]
    public async Task More_rows_overtaken_by_a_newer_filter_are_dropped(string page)
    {
        await using var place = Place.Of(page);
        await place.OpenAsync();
        var late = place.Hold();
        var more = place.MoreAsync();
        await place.UntilAsync(() => place.Reads == 2);
        Assert.True(place.Loading);

        place.Release();
        place.Mark = "yeni";
        await place.FilterAsync(Shop);
        late.SetResult();
        await more;

        Assert.Equal((place.PageSize, false), (place.Shown, place.Loading));
        await place.ShowsAsync("yeni-0", not: "ilk-");
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task A_signal_reads_the_first_page_again_quietly(string page)
    {
        await using var place = Place.Of(page);
        await place.OpenAsync();
        var answer = place.Hold();
        place.Mark = "yeni";
        place.Signal();
        await place.UntilAsync(() => place.Reads == 2);
        Assert.False(place.Loading);
        await place.ShowsAsync("ilk-0", not: "yeni-0");

        answer.SetResult();
        await place.UntilShownAsync("yeni-0");
        Assert.Equal((place.PageSize, false), (place.Shown, place.SaysChanged));
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task A_signal_during_a_load_waits_for_it_and_reads_after(string page)
    {
        await using var place = Place.Of(page);
        await place.OpenAsync();
        var answer = place.Hold();
        var loading = place.FilterAsync(Shop);
        await place.UntilAsync(() => place.Reads == 2);
        await place.SignalPassedAsync();
        Assert.Equal(2, place.Reads);

        place.Release();
        place.Mark = "yeni";
        answer.SetResult();
        await loading;
        await place.UntilShownAsync("yeni-0");
        Assert.Equal(3, place.Reads);
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Past_the_first_page_a_signal_brings_the_bar_and_yenile_reads_again(string page)
    {
        await using var place = Place.Of(page);
        await place.OpenAsync();
        await place.MoreAsync();
        place.Mark = "yeni";
        place.Signal();
        await place.UntilAsync(() => place.SaysChanged);
        Assert.Equal((2, 2 * place.PageSize), (place.Reads, place.Shown));

        await place.Screen.ClickAsync(LiveTexts.Refresh);
        Assert.Equal((false, place.PageSize), (place.SaysChanged, place.Shown));
        await place.ShowsAsync("yeni-0", not: "ilk-");
    }

    /// <summary>A failed load empties the list and says why; a failed quiet read changes nothing, and a good one clears what was said.</summary>
    [Theory]
    [MemberData(nameof(Pages))]
    public async Task A_failed_load_is_said_and_a_failed_quiet_read_is_not(string page)
    {
        await using var place = Place.Of(page);
        await place.OpenAsync();
        place.Fails = true;
        place.Signal();
        await place.UntilAsync(() => place.Reads == 2);
        await place.ShowsAsync("ilk-0", not: Refused);

        await place.FilterAsync(Shop);
        Assert.Equal(0, place.Shown);
        await place.ShowsAsync(Refused, not: "Daha fazla göster");

        (place.Fails, place.Mark) = (false, "yeni");
        place.Signal();
        await place.UntilShownAsync("yeni-0");
        await place.ShowsAsync("yeni-0", not: Refused);
    }

    /// <summary>What a failed "Daha fazla göster" said goes on Uyuşmazlıklar with the next good one; elsewhere it stays until the list is read again.</summary>
    [Theory]
    [MemberData(nameof(Pages))]
    public async Task A_failed_daha_fazla_keeps_the_rows_and_is_said(string page)
    {
        await using var place = Place.Of(page);
        await place.OpenAsync();
        place.Fails = true;
        await place.MoreAsync();
        Assert.Equal((place.PageSize, false), (place.Shown, place.Loading));
        await place.ShowsAsync(Refused);

        place.Fails = false;
        await place.MoreAsync();
        Assert.Equal(2 * place.PageSize, place.Shown);
        Assert.Equal(page != nameof(DiscrepanciesPage), (await place.HtmlAsync()).Contains(Refused, StringComparison.Ordinal));

        await place.FilterAsync(Shop);
        await place.ShowsAsync("ilk-0", not: Refused);
    }

    /// <summary>An answer that comes after the page was left disturbs nothing, whichever read it belongs to, and no signal reads for the page any more.</summary>
    [Theory]
    [MemberData(nameof(Pages))]
    public async Task An_answer_after_the_page_was_left_is_harmless(string page)
    {
        await using var place = Place.Of(page);
        await place.OpenAsync();
        var quiet = place.Hold();
        place.Signal();
        await place.UntilAsync(() => place.Reads == 2);
        var load = place.Hold();
        var loading = place.FilterAsync(Shop);
        await place.UntilAsync(() => place.Reads == 3);

        await place.LeaveAsync();
        load.SetResult();
        await loading;
        quiet.SetResult();
        place.Release();
        await place.SignalPassedAsync();
        Assert.Equal(3, place.Reads);
    }

    /// <summary>The numbers on the two facets are of the list shown: none after a failed load, the new ones after every read.</summary>
    [Fact]
    public async Task The_facets_of_the_level_report_count_with_the_list()
    {
        await using var place = Place.Of(nameof(MinMaxPage));
        await place.OpenAsync();
        await place.ShowsAsync("Min altı (1)");
        await place.MoreAsync();
        await place.ShowsAsync("Min altı (2)");

        place.Fails = true;
        await place.MoreAsync();
        await place.ShowsAsync("Min altı (2)");
        await place.FilterAsync(Shop);
        await place.ShowsAsync("Min altı", not: "Min altı (");

        place.Fails = false;
        place.Signal();
        await place.UntilShownAsync("Min altı (5)");
    }

    /// <summary>One of the pages and the server behind it; every row is named by <see cref="Mark"/> as it was when it was asked for.</summary>
    private abstract class Place : IAsyncDisposable
    {
        private readonly FakeLiveTransport live = new();
        private readonly LiveTopic topic;
        private Task gate = Task.CompletedTask;

        protected Place(LiveTopic topic, int pageSize, Action<IServiceCollection, Place> client)
        {
            (this.topic, PageSize) = (topic, pageSize);
            Screen = ComponentRenderer.CreateFor([], services =>
            {
                services.AddSingleton<ILiveTransport>(live);
                services.AddSingleton(Fake.Of<IInventoryClient>((_, _) => Task.FromResult<object>(
                    ApiResult<IReadOnlyList<BinBranchSummary>>.Success([new(Shop, "MGZ", "Mağaza", true, 1, 1), new(Depot, "DEPO", "Depo", true, 1, 1)]))));
                services.AddSingleton(Fake.Of<IStockClient>((_, _) => Task.FromResult<object>(
                    ApiResult<IReadOnlyList<StockBranchSummary>>.Success([new(Shop, "MGZ", "Mağaza"), new(Depot, "DEPO", "Depo")]))));
                services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["Cihaz yok."]))));
                services.AddSingleton(Fake.Of<IStockOperationsClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
                client(services, this);
            });
        }

        public ComponentRenderer Screen { get; }

        public int PageSize { get; }

        public string Mark { get; set; } = "ilk";

        public bool Fails { get; set; }

        /// <summary>How often the page asked for its list.</summary>
        public int Reads { get; private set; }

        public abstract int Shown { get; }

        public abstract bool Loading { get; }

        public bool SaysChanged => Screen.Parts<LiveStaleBar>().SingleOrDefault()?.Visible ?? false;

        protected HtmlRootComponent Root { get; set; }

        public static Place Of(string page) => page switch
        {
            nameof(DeliveryNotesPage) => new Place<DeliveryNotesPage, IDeliveryNotesClient, DeliveryNoteItem, DeliveryNoteList>(
                LiveTopic.Stock, 50, q => ((DeliveryNoteQuery)q).Skip, (rows, _) => new(All, rows),
                code => new(Guid.NewGuid(), code, Shop, "MGZ", Guid.Empty, "C-1", "Yılmaz", null, null, Guid.Empty, null, default, null, false, 1)),
            nameof(DiscrepanciesPage) => new Place<DiscrepanciesPage, IReceiptsClient, DiscrepancyRow, DiscrepancyList>(
                LiveTopic.Receiving, 50, q => ((DiscrepancyQuery)q).Skip, (rows, _) => new(rows, All),
                code => new(Guid.NewGuid(), Guid.Empty, code, Shop, "MGZ", Guid.Empty, "SKF", default, Guid.Empty, "RLM-1", "6205", DiscrepancyType.Short, "Eksik", 1,
                    DiscrepancyStatus.Open, "Açık", null, null, null, null)),
            nameof(CountDifferencesPage) => new Place<CountDifferencesPage, ICountsClient, CountDifferenceRow, CountDifferenceList>(
                LiveTopic.Counts, 100, q => ((CountDifferenceQuery)q).Skip, (rows, _) => new(All, rows),
                code => new(Guid.Empty, code, default, "MGZ", "AA01", Guid.Empty, "RLM-1", "6205", "Kutulu", "Adet", 2, 1, -1, null, null)),
            nameof(MissingPage) => new Place<MissingPage, ICountsClient, MissingRow, MissingList>(
                LiveTopic.Counts, 100, q => ((MissingQuery)q).Skip, (rows, _) => new(All, rows),
                code => new(Guid.NewGuid(), default, "MGZ", "AA01", Guid.Empty, "RLM-1", "6205", "SKF", "Kutulu", "Adet", true, 1, 0, 1, DocumentRef.None, code, Guid.Empty, "TL-1", null,
                    ShelfMissState.Open)),
            nameof(DistributionListsPage) => new Place<DistributionListsPage, IDistributionListsClient, DistributionListItem, DistributionListPage>(
                LiveTopic.Reservations, 50, q => ((DistributionListQuery)q).Skip, (rows, _) => new(All, rows),
                code => new(Guid.NewGuid(), code, Shop, "MGZ", default, null, null, null, 1, 0)),
            nameof(OutgoingTransfers) => new Place<OutgoingTransfers, ITransfersClient, OutgoingTransfer, OutgoingTransferPage>(
                LiveTopic.Transfers, 50, q => ((OutgoingTransferQuery)q).Skip, (rows, _) => new(All, rows),
                code => new(Guid.NewGuid(), code, Depot, "DEPO", Shop, "MGZ", 1, [])),
            nameof(TransfersPage) => new Place<TransfersPage, ITransfersClient, TransferItem, TransferPage>(
                LiveTopic.Transfers, 50, q => ((TransferQuery)q).Skip, (rows, _) => new(All, rows),
                code => new(Guid.NewGuid(), code, Depot, "DEPO", Shop, "MGZ", TransferStatus.Preparing, null, default, null, null, null, 1)),
            nameof(MinMaxPage) => new Place<MinMaxPage, IReplenishmentClient, MinMaxRow, MinMaxList>(
                LiveTopic.Stock, 50, q => ((MinMaxQuery)q).Skip, (rows, read) => new(All, rows, read, 0),
                code => new(Shop, "MGZ", Guid.NewGuid(), code, "6205", "SKF", "Adet", true, 1, 0, 0, 1, 2, 4, -1)),
            _ => throw new ArgumentOutOfRangeException(nameof(page), page, null),
        };

        public abstract Task OpenAsync();

        /// <summary>Another location is chosen; done once the list is in.</summary>
        public abstract Task FilterAsync(Guid branch);

        public abstract Task LeaveAsync();

        public Task MoreAsync() => Screen.RunAsync(() => Screen.Parts<MudButton>().Single(b => b.Class?.Contains("search-more", StringComparison.Ordinal) == true).OnClick.InvokeAsync(new()));

        /// <summary>The reads from now on are answered once the result is set.</summary>
        public TaskCompletionSource Hold()
        {
            var answer = new TaskCompletionSource();
            gate = answer.Task;
            return answer;
        }

        /// <summary>The reads from now on are answered at once.</summary>
        public void Release() => gate = Task.CompletedTask;

        /// <summary>Something changed at both locations.</summary>
        public void Signal() => live.Send(new LiveSignal(topic, [], [], [Shop, Depot]));

        /// <summary>A signal, and time enough for the page to have asked for it.</summary>
        public async Task SignalPassedAsync()
        {
            Signal();
            await Task.Delay(LiveRefresher.DefaultDelay * 3, TestContext.Current.CancellationToken);
        }

        public Task<string> HtmlAsync() => Screen.HtmlAsync(Root);

        public async Task ShowsAsync(string text, string? not = null)
        {
            var html = await HtmlAsync();
            Assert.Contains(text, html, StringComparison.Ordinal);
            if (not is not null)
            {
                Assert.DoesNotContain(not, html, StringComparison.Ordinal);
            }
        }

        public async Task UntilShownAsync(string text)
        {
            for (var i = 0; i < 200 && !(await HtmlAsync()).Contains(text, StringComparison.Ordinal); i++)
            {
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }

            await ShowsAsync(text);
        }

        public async Task UntilAsync(Func<bool> done)
        {
            for (var i = 0; i < 200; i++)
            {
                if (done())
                {
                    // What was seen is drawn once the page's own turn is over.
                    await Screen.RunAsync(() => Task.CompletedTask);
                    return;
                }

                await Task.Delay(20, TestContext.Current.CancellationToken);
            }

            Assert.Fail("The page did not follow.");
        }

        /// <summary>The rows from <paramref name="skip"/> on and the number of the read, or null for a failure: as things were when it was asked for.</summary>
        protected async Task<(IReadOnlyList<string> Codes, int Read)?> AnswerAsync(int skip)
        {
            var (mark, fails, read) = (Mark, Fails, ++Reads);
            await gate;
            return fails ? null : ([.. Enumerable.Range(skip, Math.Min(PageSize, All - skip)).Select(i => $"{mark}-{i}")], read);
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }

    private sealed class Place<TPage, TClient, TRow, TList>(LiveTopic topic, int pageSize, Func<object, int> skip, Func<IReadOnlyList<TRow>, int, TList> list, Func<string, TRow> row)
        : Place(topic, pageSize, (services, place) => services.AddSingleton(Fake.Of<TClient>(async (_, args) =>
            await ((Place<TPage, TClient, TRow, TList>)place).AnswerAsync(skip(args[0]!)) is { } answer
                ? ApiResult<TList>.Success(list([.. answer.Codes.Select(row)], answer.Read))
                : ApiResult<TList>.Failed([Refused]))))
        where TPage : IComponent
        where TClient : class
    {
        // Gidecekler's transfers draw no table while there is none.
        private MudTable<TRow>? Table => Screen.Parts<MudTable<TRow>>().SingleOrDefault();

        public override int Shown => Table?.Items?.Count() ?? 0;

        public override bool Loading => Table?.Loading ?? false;

        public override async Task OpenAsync() => Root = await Screen.ShowAsync<TPage>([]);

        public override Task FilterAsync(Guid branch) => Screen.RunAsync(() => Screen.Root<TPage>() is OutgoingTransfers part
            ? part.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(OutgoingTransfers.BranchId)] = branch }))
            : Screen.Parts<MudSelect<Guid?>>().First().ValueChanged.InvokeAsync(branch));

        public override Task LeaveAsync() => Screen.LeaveAsync<TPage>();
    }
}
