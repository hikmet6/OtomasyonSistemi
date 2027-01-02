using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Counts;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// "Görevler" of Raf Sayımı (T2-05, K11): the shelves that wait for a count, without a quantity, and the count started from
/// them. The page is drawn whole; its clients answer from here.
/// </summary>
public sealed class CountTasksScreenTests
{
    private static readonly Guid Depo = Guid.NewGuid();
    private static readonly Guid Magaza = Guid.NewGuid();

    private static CountTaskItem Waiting(Guid branch, string bin) => new(
        Guid.NewGuid(), branch, branch == Depo ? "DEPO" : "MGZ", Guid.NewGuid(), bin, new DateTimeOffset(2026, 12, 28, 6, 5, 0, TimeSpan.Zero), "Ayşe", 2, ["6205 ZZ", "7203 B"]);

    [Fact]
    public async Task The_address_opens_the_tab_with_the_shelves_who_asked_and_what_was_missing()
    {
        await using var office = new Office { Tasks = [Waiting(Depo, "AA01"), Waiting(Depo, "AA02") with { OpenCountId = Guid.NewGuid(), OpenCountCode = "SAY-000012", OpenCountStatus = CountStatus.PendingApproval }] };
        var html = await office.OpenAsync();

        Assert.All(["Sayım görevleri (2)", "Kaç kez", "AA01", "DEPO", "Ayşe", "28.12.2026 09:05", "6205 ZZ, 7203 B", "SAY-000012 aç", "Onay bekliyor"],
            text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Single(office.Screen.Buttons("Sayıma başla")); // the other shelf is being counted
        Assert.Equal($"/sayim/{office.Tasks[1].OpenCountId}", office.Screen.Button("SAY-000012 aç").Href);
    }

    [Fact]
    public async Task Counting_starts_from_a_task_after_the_question_and_opens_the_count()
    {
        await using var office = new Office { Tasks = [Waiting(Depo, "AA01")] };
        await office.OpenAsync();

        await office.Screen.ClickAsync("Sayıma başla");

        Assert.Contains("AA01 rafı sayıma açılacak.", Assert.Single(office.Questions), StringComparison.Ordinal);
        Assert.DoesNotContain("mal giremez", office.Questions[0], StringComparison.Ordinal); // entries stay open: the setting of the summary
        var started = Assert.Single(office.Started);
        Assert.Equal(office.Tasks[0].BinId, started.BinId);
        Assert.NotNull(started.IdempotencyKey);
        Assert.EndsWith($"/sayim/{office.Count}", office.Navigation.Uri, StringComparison.Ordinal);
    }

    /// <summary>T2-10, K1, K6: Gelenler waits among the shelves, by its name, and starts with its own question.</summary>
    [Fact]
    public async Task Gelenler_waits_with_the_shelves_and_is_asked_about_by_its_name()
    {
        await using var office = new Office { Tasks = [Waiting(Depo, BinAreas.IncomingCode) with { BinKind = BinKind.Incoming }] };
        var html = await office.OpenAsync();
        Assert.Contains("<b>Gelenler</b>", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Gelenler sayımına başla\"", html, StringComparison.Ordinal);

        await office.Screen.ClickAsync("Sayıma başla");

        Assert.StartsWith("Gelenler sayıma açılacak. Sayım bitene kadar Gelenler'den mal çıkamaz", Assert.Single(office.Questions), StringComparison.Ordinal);
        Assert.Equal(office.Tasks[0].BinId, Assert.Single(office.Started).BinId);
    }

    /// <summary>T2-10, K1: the start box takes a shelf, Gelenler or Hasarlı, and the question is of the place chosen.</summary>
    [Fact]
    public async Task The_start_box_takes_the_areas_that_are_counted()
    {
        await using var office = new Office();
        await office.OpenAsync();
        await office.Screen.RunAsync(() => office.Screen.Parts<MudSelect<Guid?>>().First().ValueChanged.InvokeAsync(Depo));
        await office.HtmlAsync();
        var box = Assert.Single(office.Screen.Parts<BinPicker>());
        Assert.Equal([BinKind.Shelf, BinKind.Incoming, BinKind.Damaged], box.Kinds);

        var damaged = new BinInfo(Guid.NewGuid(), Depo, "DEPO", BinKind.Damaged, BinAreas.DamagedCode, null, true, true);
        await office.Screen.RunAsync(() => box.ValueChanged.InvokeAsync(damaged));
        await office.Screen.ClickAsync("Başla");

        Assert.StartsWith("Hasarlı sayıma açılacak.", Assert.Single(office.Questions), StringComparison.Ordinal);
        Assert.Equal(damaged.Id, Assert.Single(office.Started).BinId);
    }

    [Fact]
    public async Task Only_who_counts_there_may_start()
    {
        await using var reader = new Office(canCount: false) { Tasks = [Waiting(Depo, "AA01")] };
        Assert.Contains("AA01", await reader.OpenAsync(), StringComparison.Ordinal);
        Assert.Empty(reader.Screen.Buttons("Sayıma başla"));

        // Every location is shown; the caller may operate only at the first.
        await using var both = new Office { Tasks = [Waiting(Magaza, "BB01"), Waiting(Depo, "AA01")] };
        Assert.Contains("BB01", await both.OpenAsync(), StringComparison.Ordinal);
        await both.Screen.ClickAsync("Sayıma başla");
        Assert.Equal(both.Tasks[1].BinId, Assert.Single(both.Started).BinId);
    }

    [Fact]
    public async Task A_mark_on_another_device_brings_its_shelf_and_the_rest_comes_with_more()
    {
        await using var office = new Office();
        Assert.Contains("Sayım bekleyen yer yok.", await office.OpenAsync(), StringComparison.Ordinal);

        office.Tasks = [.. Enumerable.Range(1, 60).Select(i => Waiting(Depo, $"AA{i}"))];
        office.Live.Send(new LiveSignal(LiveTopic.Counts, [], [], [Depo]));
        for (var i = 0; i < 100 && !(await office.HtmlAsync()).Contains("AA50", StringComparison.Ordinal); i++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        var html = await office.HtmlAsync();
        Assert.Contains("Sayım görevleri (60)", html, StringComparison.Ordinal);
        Assert.Contains(">AA50<", html, StringComparison.Ordinal);
        Assert.DoesNotContain(">AA51<", html, StringComparison.Ordinal);

        await office.Screen.ClickAsync("Daha fazla göster (50 / 60)");
        Assert.Contains(">AA60<", await office.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>The shelves of the location before must not stand under the name of the new one, nor "none" for one that was not read (P-6).</summary>
    [Fact]
    public async Task A_new_location_that_cannot_be_read_shows_no_shelves_of_the_one_before()
    {
        await using var office = new Office { Tasks = [Waiting(Depo, "AA01")] };
        Assert.Contains("AA01", await office.OpenAsync(), StringComparison.Ordinal);

        office.TasksFail = true;
        await office.Screen.RunAsync(() => office.Screen.Parts<MudSelect<Guid?>>().First().ValueChanged.InvokeAsync(Magaza));

        var html = await office.HtmlAsync();
        Assert.Contains("Sunucuya ulaşılamadı.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>AA01</b>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Sayım bekleyen yer yok.", html, StringComparison.Ordinal);
    }

    /// <summary>"Başla" first asks for the shelf's last count: until the question is answered the location stays, or the count would start at the one before.</summary>
    [Fact]
    public async Task The_location_stays_while_a_count_is_being_started()
    {
        await using var office = new Office { WorksAtBoth = true };
        await office.OpenAsync();
        await office.Screen.RunAsync(() => office.LocationBox.ValueChanged.InvokeAsync(Depo));
        await office.Screen.RunAsync(() => office.Screen.Parts<BinPicker>().Single().ValueChanged.InvokeAsync(
            new BinInfo(office.ShelfOf(Depo), Depo, "DEPO", BinKind.Shelf, "AA01", null, true, true)));
        Assert.False(office.LocationBox.Disabled);

        var history = office.Hold();
        var starting = office.Screen.ClickAsync("Başla");
        Assert.True(office.LocationBox.Disabled);
        Assert.Empty(office.Started);

        history.SetResult();
        await starting;
        Assert.Equal(office.ShelfOf(Depo), Assert.Single(office.Started).BinId);
        Assert.False(office.LocationBox.Disabled);
    }

    /// <summary>A shelf to be counted was chosen, and then another location: "Başla" has no shelf any more and starts no count at the one before.</summary>
    [Fact]
    public async Task A_shelf_chosen_at_the_location_before_is_not_counted_any_more()
    {
        await using var office = new Office { WorksAtBoth = true };
        await office.OpenAsync();
        await office.Screen.RunAsync(() => office.LocationBox.ValueChanged.InvokeAsync(Depo));
        await office.Screen.RunAsync(() => office.Screen.Parts<BinPicker>().Single().ValueChanged.InvokeAsync(
            new BinInfo(office.ShelfOf(Depo), Depo, "DEPO", BinKind.Shelf, "AA01", null, true, true)));
        Assert.False(office.Screen.Button("Başla").Disabled);

        await office.Screen.RunAsync(() => office.LocationBox.ValueChanged.InvokeAsync(Magaza));
        var start = office.Screen.Button("Başla");
        await office.Screen.RunAsync(() => start.OnClick.InvokeAsync(new()));
        Assert.Empty(office.Started);
        Assert.True(start.Disabled);
    }

    /// <summary>"Sayılmamış raflar": a shelf of the location before is gone as soon as another one is chosen; a tap on it would start a count there.</summary>
    [Fact]
    public async Task An_uncounted_shelf_of_the_location_before_cannot_be_counted_any_more()
    {
        await using var office = new Office { WorksAtBoth = true };
        await office.OpenAsync();
        await office.Screen.RunAsync(() => office.LocationBox.ValueChanged.InvokeAsync(Depo));
        await office.GoToAsync("/sayim?sekme=sayilmamis");
        Assert.Contains("<b>AA01</b>", await office.HtmlAsync(), StringComparison.Ordinal);

        var shelves = new TaskCompletionSource();
        office.UncountedHeld = shelves.Task;
        var choosing = office.Screen.RunAsync(() => office.LocationBox.ValueChanged.InvokeAsync(Magaza));
        _ = office.TapShelvesAsync();
        Assert.Empty(office.Started);
        Assert.DoesNotContain("<b>AA01</b>", await office.HtmlAsync(), StringComparison.Ordinal);

        shelves.SetResult();
        await choosing;
        Assert.Contains("<b>BB01</b>", await office.HtmlAsync(), StringComparison.Ordinal);
        await office.TapShelvesAsync();
        Assert.Equal(office.ShelfOf(Magaza), Assert.Single(office.Started).BinId);
    }

    /// <summary>T2-10: the full counts have a tab and an address of their own.</summary>
    [Fact]
    public async Task The_full_counts_have_their_own_tab()
    {
        await using var office = new Office();
        await office.OpenAsync();
        await office.GoToAsync("/sayim?sekme=tam");
        Assert.Contains("Bitmiş tam sayım yok.", await office.HtmlAsync(), StringComparison.Ordinal);
        Assert.Contains("TS-000004", await office.HtmlAsync(), StringComparison.Ordinal);
        Assert.Contains("Tam sayım (1)", await office.HtmlAsync(), StringComparison.Ordinal);

        // Its chip writes that address; the page keeps its tabs to itself.
        office.OpenRounds = 0;
        await office.GoToAsync("/sayim?sekme=acik");
        Assert.DoesNotContain("Tam sayım (", await office.HtmlAsync(), StringComparison.Ordinal);
        var chips = office.Screen.Parts<IComponent>().Single(p => p.GetType().Name == "FacetChips`1");
        var chosen = chips.GetType().GetProperty("SelectedChanged")!.GetValue(chips)!;
        var rounds = Enum.Parse(chips.GetType().GetGenericArguments()[0], "Rounds");
        await office.Screen.RunAsync(() => (Task)chosen.GetType().GetMethod("InvokeAsync", [rounds.GetType()])!.Invoke(chosen, [rounds])!);
        Assert.EndsWith("/sayim?sekme=tam", office.Navigation.Uri, StringComparison.Ordinal);
    }

    /// <summary>What went wrong on the tab before says nothing about this one (P-10).</summary>
    [Fact]
    public async Task An_error_of_another_tab_goes_when_the_tasks_are_opened()
    {
        await using var office = new Office { ListFails = true };
        await office.OpenAsync();
        await office.GoToAsync("/sayim?sekme=acik");
        Assert.Contains("Sayımlar okunamadı.", await office.HtmlAsync(), StringComparison.Ordinal);

        await office.GoToAsync("/sayim?sekme=gorev");

        Assert.DoesNotContain("Sayımlar okunamadı.", await office.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>The counts of a tab left meanwhile come late: the list opened since is still being read, and says so (SOLID-10 E-bug-2).</summary>
    [Fact]
    public async Task A_late_answer_of_the_tab_before_does_not_end_the_reading_of_the_list()
    {
        await using var office = new Office();
        await office.OpenAsync();
        var before = office.Hold();
        await office.GoToAsync("/sayim?sekme=tam");
        var list = office.Hold();
        await office.GoToAsync("/sayim?sekme=acik");
        bool Reads() => office.Screen.Parts<MudTable<CountListItem>>().Single().Loading;
        Assert.True(Reads());

        before.SetResult();
        await Task.Delay(100, TestContext.Current.CancellationToken);
        await office.HtmlAsync();
        Assert.True(Reads());

        list.SetResult();
        for (var i = 0; i < 60 && Reads(); i++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.False(Reads());
    }

    private sealed class Office : IAsyncDisposable
    {
        private readonly Dictionary<Guid, Guid> shelves = new() { [Depo] = Guid.NewGuid(), [Magaza] = Guid.NewGuid() };
        private Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent root;
        private Task answers = Task.CompletedTask;

        public Office(bool canCount = true)
        {
            string[] permissions = canCount ? [InventoryPermissions.CountsView, InventoryPermissions.CountsPerform] : [InventoryPermissions.CountsView];
            Screen = ComponentRenderer.CreateFor(permissions, services =>
            {
                services.AddSingleton<ILiveTransport>(Live);
                services.AddSingleton<NavigationManager>(Navigation);
                services.AddSupplyValueFromQueryProvider();
                services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<ICountsClient>(async (name, args) =>
                {
                    await answers;
                    return name switch
                    {
                        nameof(ICountsClient.GetSummaryAsync) => ApiResult<CountSummary>.Success(new(1, 0, 0, LocksEntry: false, OpenTasks: Tasks.Count, TasksToCount: Tasks.Count(t => t.OpenCountId is null), OpenRounds: OpenRounds)),
                        nameof(ICountsClient.GetTasksAsync) => Page((CountTaskQuery)args[0]!),
                        nameof(ICountsClient.ListAsync) => ListFails ? ApiResult<CountList>.Failed(["Sayımlar okunamadı."]) : ApiResult<CountList>.Success(new(0, [])),
                        nameof(ICountsClient.StartAsync) => Start((StartCountRequest)args[0]!),
                        nameof(ICountsClient.GetUncountedAsync) => await ShelvesAsync(((UncountedQuery)args[0]!).BranchId),
                        _ => throw new NotSupportedException(name),
                    };
                }));
                services.AddSingleton(Fake.Of<ICountRoundsClient>((_, _) => Task.FromResult<object>(ApiResult<CountRoundPage>.Success(new(1,
                    [new CountRoundItem(Guid.NewGuid(), "TS-000004", Depo, "DEPO", default, "Ayşe", null, null, null, 210, 124)])))));
                services.AddSingleton(Fake.Of<IInventoryClient>((_, _) => Task.FromResult<object>(
                    ApiResult<IReadOnlyList<BinBranchSummary>>.Success([new(Depo, "DEPO", "Depo", true, 9, 9), new(Magaza, "MGZ", "Mağaza", WorksAtBoth, 9, 9)]))));
                services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["Aygıt yok."]))));
                services.AddSingleton(Fake.Of<IDialogService>((_, args) =>
                {
                    Questions.Add((string)args[1]!);
                    return Task.FromResult<object>(true);
                }));
            });
        }

        public ComponentRenderer Screen { get; }

        public MudSelect<Guid?> LocationBox => Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon");

        public FakeLiveTransport Live { get; } = new();

        public Recorded Navigation { get; } = new();

        public IReadOnlyList<CountTaskItem> Tasks { get; set; } = [];

        public bool TasksFail { get; set; }

        public int OpenRounds { get; set; } = 1;

        public bool ListFails { get; init; }

        /// <summary>The user may count at the second location too.</summary>
        public bool WorksAtBoth { get; init; }

        /// <summary>The shelves nobody counted lately are answered after this; each location has one.</summary>
        public Task UncountedHeld { get; set; } = Task.CompletedTask;

        public List<string> Questions { get; } = [];

        public List<StartCountRequest> Started { get; } = [];

        public Guid Count { get; } = Guid.NewGuid();

        /// <summary>What is asked of the counts from now on is answered when the test says.</summary>
        public TaskCompletionSource Hold()
        {
            var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            answers = held.Task;
            return held;
        }

        private object Page(CountTaskQuery query) => TasksFail ? ApiResult<CountTaskList>.Failed(["Sunucuya ulaşılamadı."]) : ApiResult<CountTaskList>.Success(new(Tasks.Count, [.. Tasks.Skip(query.Skip).Take(query.Take)]));

        public Guid ShelfOf(Guid branch) => shelves[branch];

        private async Task<object> ShelvesAsync(Guid branch)
        {
            await UncountedHeld;
            return ApiResult<UncountedBinList>.Success(new(1, 0, [new(ShelfOf(branch), branch == Depo ? "AA01" : "BB01", true, null, null, null)]));
        }

        /// <summary>A tap on every shelf that stands in "Sayılmamış raflar".</summary>
        public Task TapShelvesAsync() => Screen.RunAsync(async () =>
        {
            var table = Screen.Parts<MudTable<UncountedBin>>().Single();
            foreach (var shelf in table.Items!.ToList())
            {
                await table.OnRowClick.InvokeAsync(new TableRowClickEventArgs<UncountedBin>(new(), new MudTr(), shelf));
            }
        });

        private object Start(StartCountRequest request)
        {
            Started.Add(request);
            return ApiResult<CountDetail>.Success(new(
                new CountListItem(Count, "SAY-000013", Depo, "DEPO", request.BinId, "AA01", CountStatus.Counting, default, null, null, 0, false, null), null, []));
        }

        public async Task<string> OpenAsync()
        {
            root = await Screen.ShowAsync<CountsPage>([]);
            return await HtmlAsync();
        }

        public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

        /// <summary>A link to another tab of the open page.</summary>
        public Task GoToAsync(string address) => Screen.RunAsync(() =>
        {
            Navigation.Follow(address);
            return Task.CompletedTask;
        });

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }

    private sealed class Recorded : NavigationManager
    {
        public Recorded() => Initialize("https://localhost/", "https://localhost/sayim?sekme=gorev");

        public void Follow(string address)
        {
            Uri = ToAbsoluteUri(address).AbsoluteUri;
            NotifyLocationChanged(isInterceptedLink: true);
        }

        protected override void NavigateToCore(string uri, NavigationOptions options) => Uri = ToAbsoluteUri(uri).AbsoluteUri;
    }
}
