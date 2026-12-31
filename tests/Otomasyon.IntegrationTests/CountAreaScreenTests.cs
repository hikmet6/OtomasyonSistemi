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
/// The screen of one count, drawn whole, when an area is counted (T2-10, K1, K2, K5): it is named, it is not said to stay locked,
/// and only the approver learns what waits there for a decision.
/// </summary>
public sealed class CountAreaScreenTests
{
    private static readonly Guid Depo = Guid.NewGuid();

    [Theory]
    [InlineData(BinKind.Incoming, "Gelenler", "Gelenler'deki ürünleri sayıp ekleyin.")]
    [InlineData(BinKind.Damaged, "Hasarlı", "Hasarlı'daki her şeyi sayın.")]
    public async Task The_counter_is_told_what_to_count_and_that_the_area_opened(BinKind place, string name, string asked)
    {
        await using var office = new Office(place, CountStatus.Counting, InventoryPermissions.CountsPerform);
        var counting = await office.OpenAsync();
        Assert.Contains($"SAY-000013 · {name}", counting, StringComparison.Ordinal);
        Assert.Contains(asked, counting, StringComparison.Ordinal);
        Assert.Equal(place == BinKind.Incoming, counting.Contains(CountTexts.OnlyToShelve, StringComparison.Ordinal));
        Assert.DoesNotContain("Karar bekliyor", counting, StringComparison.Ordinal);

        await office.Screen.ClickAsync("Sayımı bitir (0)");

        Assert.Equal(place, Assert.Single(office.Finishing)["Place"]);
        var sent = await office.HtmlAsync();
        Assert.Contains($"Sayım gönderildi, onay bekliyor. {name} açıldı.", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("kilitli kalır", sent, StringComparison.Ordinal);
        Assert.Empty(office.Reviews); // the counter never asks for what was compared

        // The walk goes on at its first shelf: an area lies between none of them.
        await office.Screen.ClickAsync("Sonraki raf");
        Assert.StartsWith("AA02 rafı sayıma açılacak.", Assert.Single(office.Questions), StringComparison.Ordinal);
    }

    /// <summary>Locations that could not be read take no right away: the page shows its buttons and the server decides, as on the other documents (E-bug-7).</summary>
    [Theory]
    [InlineData(CountStatus.Counting, "Sayımı bitir (0)")]
    [InlineData(CountStatus.PendingApproval, "Onayla ve düzelt")]
    public async Task Without_the_list_of_locations_the_count_goes_on_and_the_server_decides(CountStatus status, string button)
    {
        await using var office = new Office(BinKind.Shelf, status, InventoryPermissions.CountsPerform, InventoryPermissions.CountsApprove) { LocationsFail = true };
        var html = await office.OpenAsync();
        Assert.DoesNotContain("yalnız görüntüleme erişiminiz var", html, StringComparison.Ordinal);
        Assert.NotEmpty(office.Screen.Buttons(button));

        // A list that was read and does not name the location still says no.
        await using var seen = new Office(BinKind.Shelf, status, InventoryPermissions.CountsPerform, InventoryPermissions.CountsApprove) { CanOperate = false };
        await seen.OpenAsync();
        Assert.Empty(seen.Screen.Buttons(button));
    }

    /// <summary>What was sent is news only while it still stands so: the approver may send it back or decide it while the page is open.</summary>
    [Theory]
    [InlineData(CountStatus.Counting, "Onaylayan yeniden sayılmasını istedi: tekrar · Gelenler bu arada açıktı; baştan sayın.")]
    [InlineData(CountStatus.Approved, "Sayım onaylandı.")]
    [InlineData(CountStatus.Cancelled, "Sayım iptal edildi; stok değişmedi, Gelenler açık.")]
    public async Task The_band_of_a_finish_goes_when_the_count_moved_on(CountStatus next, string said)
    {
        await using var office = new Office(BinKind.Incoming, CountStatus.Counting, InventoryPermissions.CountsPerform);
        await office.OpenAsync();
        await office.Screen.ClickAsync("Sayımı bitir (0)");
        Assert.Contains("Sayım gönderildi, onay bekliyor.", await office.HtmlAsync(), StringComparison.Ordinal);

        await office.BecomesAsync(next);

        var html = await office.HtmlAsync();
        Assert.Contains(said, html, StringComparison.Ordinal);
        Assert.DoesNotContain("Sayım gönderildi", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelling_says_whether_the_area_is_locked_still()
    {
        await using var counting = new Office(BinKind.Incoming, CountStatus.Counting, InventoryPermissions.CountsPerform);
        await counting.OpenAsync();
        await counting.Screen.ClickAsync("İptal et");
        Assert.Contains("Gelenler yeniden açılır", Assert.Single(counting.Questions), StringComparison.Ordinal);

        await using var waiting = new Office(BinKind.Incoming, CountStatus.PendingApproval, InventoryPermissions.CountsApprove);
        await waiting.OpenAsync();
        await waiting.Screen.ClickAsync("İptal et");
        Assert.Contains("Gelenler açık kalır", Assert.Single(waiting.Questions), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_approver_sees_what_waits_for_a_decision_and_when_the_system_was_read()
    {
        await using var office = new Office(BinKind.Damaged, CountStatus.PendingApproval, InventoryPermissions.CountsApprove);
        var html = await office.OpenAsync();

        Assert.All(["Karar bekliyor: MK-000012, 6205 · RLM-1 · Kutulu · 5 Adet", "Eksik 2", "Sistem: sayım bittiği andaki miktar."], text => Assert.Contains(text, html, StringComparison.Ordinal));

        await office.Screen.ClickAsync("Onayla ve düzelt");
        Assert.Equal(CountTexts.ApproveQuestion(1, 0, BinKind.Damaged), Assert.Single(office.Questions));
        Assert.Contains("Sayım onaylandı: 1 ürün eksik yazıldı.", office.Said);
    }

    /// <summary>Review E-C-1, E-I-1: what the book did not have at the finish, and what it got since, stand beside the differences.</summary>
    [Fact]
    public async Task The_approver_sees_what_may_be_counted_and_booked_twice()
    {
        await using var office = new Office(BinKind.Incoming, CountStatus.PendingApproval, InventoryPermissions.CountsApprove);
        Assert.DoesNotContain(CountTexts.MaybeBookedAlready, await office.OpenAsync(), StringComparison.Ordinal);

        var receipt = new DocumentRef(DocumentKind.GoodsReceipt, Guid.NewGuid());
        office.InDocuments = [new(receipt, "MK-000012", CountDocumentState.AwaitingControl, Guid.NewGuid(), "RLM-1", "6205", 10, "Adet")];
        office.Moved = [new(Guid.NewGuid(), "RLM-1", "6205", MovementKind.Move, new DocumentRef(DocumentKind.PutawayList, Guid.NewGuid()), "RL-000003", false, 2, "Adet", new DateTimeOffset(2026, 11, 3, 22, 30, 0, TimeSpan.Zero))];
        var html = await office.OpenAsync();

        Assert.All([CountTexts.InDocumentsTitle, CountTexts.InDocument(office.InDocuments[0]), CountTexts.MaybeCounted, CountTexts.MovedSince(office.Moved[0]), CountTexts.MovedSinceTitle(BinKind.Incoming), CountTexts.MaybeBookedAlready],
            text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Contains("MK-000012", html, StringComparison.Ordinal);
        Assert.DoesNotContain($"/mal-kabul/{receipt.Id}", html, StringComparison.Ordinal);

        await using var reader = new Office(BinKind.Incoming, CountStatus.PendingApproval, InventoryPermissions.CountsApprove, InventoryPermissions.ReceivingView) { InDocuments = office.InDocuments };
        Assert.Contains($"/mal-kabul/{receipt.Id}", await reader.OpenAsync(), StringComparison.Ordinal);
    }

    /// <summary>A receipt opened while the approver looked: the approval is refused and the panel shows it by itself.</summary>
    [Fact]
    public async Task An_approval_on_an_old_picture_shows_the_present_one()
    {
        await using var office = new Office(BinKind.Incoming, CountStatus.PendingApproval, InventoryPermissions.CountsApprove) { IsBehind = true };
        await office.OpenAsync();
        office.InDocuments = [new(new DocumentRef(DocumentKind.GoodsReceipt, Guid.NewGuid()), "MK-000012", CountDocumentState.AwaitingControl, Guid.NewGuid(), "RLM-1", "6205", 10, "Adet")];

        await office.Screen.ClickAsync("Onayla ve düzelt");

        var html = await office.HtmlAsync();
        Assert.All([CountTexts.StampChanged(BinKind.Incoming), "MK-000012", CountTexts.InDocument(office.InDocuments[0])], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Contains(CountTexts.StampChanged(BinKind.Incoming), html[html.IndexOf("class=\"count-bar", StringComparison.Ordinal)..], StringComparison.Ordinal); // where it was pressed
        Assert.Equal(2, office.Reviews.Count);

        Assert.DoesNotContain("bar-silent", html, StringComparison.Ordinal); // the bar makes room for it

        // The next try has its own answer.
        await office.Screen.ClickAsync("İptal et");
        html = await office.HtmlAsync();
        Assert.Contains("Bağlantı yok.", html, StringComparison.Ordinal);
        Assert.DoesNotContain(CountTexts.StampChanged(BinKind.Incoming), html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Sent_back_the_area_is_said_to_be_locked_again(bool locksEntry)
    {
        await using var office = new Office(BinKind.Incoming, CountStatus.PendingApproval, InventoryPermissions.CountsApprove) { LocksEntry = locksEntry };
        await office.OpenAsync();

        await office.Screen.ClickAsync("Yeniden say");

        Assert.Equal(CountTexts.ReturnWarning(BinKind.Incoming, locksEntry), Assert.Single(office.SendingBack)["Warning"]);

        Assert.Contains("Sayım yeniden sayılmak üzere geri gönderildi; Gelenler yeniden kilitlendi.", office.Said);
    }

    [Fact]
    public async Task A_shelf_says_nothing_of_an_area()
    {
        await using var office = new Office(BinKind.Shelf, CountStatus.PendingApproval, InventoryPermissions.CountsApprove);
        var html = await office.OpenAsync();
        Assert.Contains("SAY-000013 · AA01", html, StringComparison.Ordinal);
        Assert.DoesNotContain("sayım bittiği andaki", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Karar bekliyor", html, StringComparison.Ordinal);

        await office.Screen.ClickAsync("Yeniden say");
        Assert.Contains("Sayım yeniden sayılmak üzere geri gönderildi; raf kilitli kalır.", office.Said);
        Assert.Null(Assert.Single(office.SendingBack)["Warning"]);
    }

    /// <summary>The window itself shows what sending back does.</summary>
    [Theory]
    [InlineData("Gelenler bu arada açıktı; sayım baştan yapılır.")]
    [InlineData(null)]
    public async Task The_window_of_sending_back_shows_its_warning(string? warning)
    {
        await using var screen = ComponentRenderer.CreateFor([InventoryPermissions.CountsApprove], services =>
            services.AddSingleton(Fake.Of<ICountsClient>((name, _) => throw new NotSupportedException(name))));
        var windows = await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<ReturnCountDialog>("Yeniden say", new DialogParameters { ["Warning"] = warning }));
        var html = await screen.HtmlAsync(windows);

        Assert.Contains("Yeniden say", html, StringComparison.Ordinal);
        Assert.Equal(warning is not null, html.Contains("mud-alert", StringComparison.Ordinal));
        Assert.Contains(warning ?? string.Empty, html, StringComparison.Ordinal);
    }

    /// <summary>T2-10, K1, K6: the reports narrow to the areas that are counted, or that goods are picked from.</summary>
    [Fact]
    public async Task The_reports_can_be_narrowed_to_an_area()
    {
        await using var office = new Office(BinKind.Incoming, CountStatus.Counting, InventoryPermissions.CountsDifferences);

        await office.Screen.ShowAsync<CountDifferencesPage>([]);
        await office.Screen.RunAsync(() => office.Screen.Parts<MudSelect<Guid?>>()[0].ValueChanged.InvokeAsync(Depo));
        var differences = Assert.Single(office.Screen.Parts<BinPicker>());
        Assert.Equal([BinKind.Shelf, BinKind.Incoming, BinKind.Damaged], differences.Kinds);

        // At 1024 px beside the menu its ten columns fit with close cells only.
        Assert.Equal("close-cells", Assert.Single(office.Screen.Parts<MudTable<CountDifferenceRow>>()).Class);

        await office.Screen.ShowAsync<MissingPage>([]);
        await office.Screen.RunAsync(() => office.Screen.Parts<MudSelect<Guid?>>()[^1].ValueChanged.InvokeAsync(Depo));
        var missing = office.Screen.Parts<BinPicker>().Single(p => p != differences);
        Assert.Equal([BinKind.Shelf, BinKind.Incoming], missing.Kinds);
        Assert.Equal(("AA01 ya da gelenler", "AA01 ya da gelenler"), (differences.Placeholder, missing.Placeholder));

        // A sixth of a 1024 px screen beside the menu left no room for a shelf's code between the box's two buttons;
        // half of it (a third from 1280 px on) shows the whole hint.
        Assert.Equal(2, office.Screen.Parts<MudItem>().Count(i => (i.xs, i.sm, i.md, i.lg) == (12, 6, 0, 4)));
    }

    private sealed class Office : IAsyncDisposable
    {
        private readonly BinKind place;
        private CountStatus status;
        private readonly FakeLiveTransport live = new();
        private Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent root;

        public Office(BinKind place, CountStatus status, params string[] permissions)
        {
            (this.place, this.status) = (place, status);
            Screen = ComponentRenderer.CreateFor([InventoryPermissions.CountsView, .. permissions], services =>
            {
                services.AddSingleton<ILiveTransport>(live);
                services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["Aygıt yok."]))));
                services.AddSingleton(Fake.Of<ICountsClient>((name, _) => Task.FromResult<object>(name switch
                {
                    nameof(ICountsClient.GetAsync) => ApiResult<CountDetail>.Success(Detail),
                    nameof(ICountsClient.GetSummaryAsync) => ApiResult<CountSummary>.Success(new(1, 0, 0, LocksEntry)),
                    nameof(ICountsClient.GetReviewAsync) => Review(),
                    nameof(ICountsClient.GetUncountedAsync) => ApiResult<UncountedBinList>.Success(new(2, 0, [new(Guid.NewGuid(), "ZZ01", true, null, null, null), new(Guid.NewGuid(), "AA02", true, null, null, null)])),
                    nameof(ICountsClient.ListAsync) => ApiResult<CountList>.Success(new(0, [])),
                    nameof(ICountsClient.StartAsync) => ApiResult<CountDetail>.Failed(["Raf sayımda."]),
                    nameof(ICountsClient.CancelAsync) => ApiResult<CountDetail>.Failed(["Bağlantı yok."]),
                    nameof(ICountsClient.GetDifferencesAsync) => ApiResult<CountDifferenceList>.Success(new(0, [])),
                    nameof(ICountsClient.GetMissingAsync) => ApiResult<MissingList>.Success(new(0, [])),
                    nameof(ICountsClient.ApproveAsync) when IsBehind => ApiResult<ApproveCountResult>.Failed(
                        new ApiResult { Errors = ["Sayım değişti."], Fields = new Dictionary<string, IReadOnlyList<string>> { ["stamp"] = ["Sayım değişti."] } }),
                    nameof(ICountsClient.ApproveAsync) => ApiResult<ApproveCountResult>.Success(new(Guid.NewGuid(), false, 1, 0)),
                    _ => throw new NotSupportedException(name),
                })));
                services.AddSingleton(Fake.Of<ICountRoundsClient>((_, _) => Task.FromResult<object>(ApiResult<CountRoundPage>.Success(new(0, [])))));
                services.AddSingleton(Fake.Of<IStockOperationsClient>((_, _) => Task.FromResult<object>(
                    ApiResult<IReadOnlyList<StockReasonInfo>>.Success([new(Guid.NewGuid(), "Sayım farkı", StockReasonScope.CountDifference, false, 1, true)]))));
                services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => Task.FromResult<object>(name == nameof(IInventoryClient.GetBinBranchesAsync)
                    ? LocationsFail ? ApiResult<IReadOnlyList<BinBranchSummary>>.Failed(["Bağlantı yok."]) : ApiResult<IReadOnlyList<BinBranchSummary>>.Success([new(Depo, "DEPO", "Depo", CanOperate, 9, 9)])
                    : ApiResult<IReadOnlyList<StorageConditionInfo>>.Success([]))));
                services.AddSingleton(Fake.Of<IDialogService>((name, args) =>
                {
                    if (name == nameof(IDialogService.ShowMessageBoxAsync))
                    {
                        Questions.Add((string)args[1]!);
                        return Task.FromResult<object>(true);
                    }

                    if ((string)args[0]! == "Yeniden say")
                    {
                        SendingBack.Add(((DialogParameters)args[1]!).ToDictionary(p => p.Key, p => p.Value));
                        this.status = CountStatus.Counting;
                        return Task.FromResult<object>(Fake.Of<IDialogReference>((_, _) => Task.FromResult<object>(DialogResult.Ok(Detail))));
                    }

                    Finishing.Add(((DialogParameters)args[1]!).ToDictionary(p => p.Key, p => p.Value));
                    this.status = CountStatus.PendingApproval;
                    return Task.FromResult<object>(Fake.Of<IDialogReference>((_, _) => Task.FromResult<object>(DialogResult.Ok(new SubmitCountResult(CountStatus.PendingApproval)))));
                }));
            });
        }

        public ComponentRenderer Screen { get; }

        public List<string> Questions { get; } = [];

        public List<Dictionary<string, object?>> Finishing { get; } = [];

        public List<Dictionary<string, object?>> SendingBack { get; } = [];

        public List<Guid> Reviews { get; } = [];

        public bool LocksEntry { get; init; } = true;

        /// <summary>The user may work at the count's location.</summary>
        public bool CanOperate { get; init; } = true;

        /// <summary>The list of locations is not answered.</summary>
        public bool LocationsFail { get; init; }

        /// <summary>The server finds the approver's stamp out of date.</summary>
        public bool IsBehind { get; init; }

        public IReadOnlyList<CountDocumentGoods> InDocuments { get; set; } = [];

        public IReadOnlyList<CountMovedSince> Moved { get; set; } = [];

        /// <summary>Somebody else moved the count on; waits until the page has read it again.</summary>
        public async Task BecomesAsync(CountStatus next)
        {
            status = next;
            live.Send(new LiveSignal(LiveTopic.Counts, [], [], [Depo]));
            for (var i = 0; i < 100 && (await HtmlAsync()).Contains("Sayım gönderildi", StringComparison.Ordinal); i++)
            {
                await Task.Delay(50, TestContext.Current.CancellationToken);
            }
        }

        public IReadOnlyList<string> Said => [.. Screen.Service<ISnackbar>().ShownSnackbars.Select(s => s.Message!)];

        private CountDetail Detail => new(
            new CountListItem(Guid.NewGuid(), "SAY-000013", Depo, "DEPO", Guid.NewGuid(), place == BinKind.Shelf ? "AA01" : BinAreas.CodeOf(place), status, default, null, null, 0, false, null)
            {
                BinKind = place,
            }, status == CountStatus.Counting && Finishing.Count > 0 ? "tekrar" : null, []);

        private ApiResult<CountReview> Review()
        {
            Reviews.Add(Guid.NewGuid());
            var product = Guid.NewGuid();
            return ApiResult<CountReview>.Success(new CountReview(
                Detail.Header, [], [new CountReviewRow(product, "RLM-1", "6205", Guid.NewGuid(), "Kutulu", Guid.NewGuid(), "Adet", 7, 5, -2)], "stamp", [])
            {
                InDocuments = InDocuments,
                MovedSinceFinish = Moved,
                Held = place == BinKind.Damaged ? [new CountHeldGoods(Guid.NewGuid(), "MK-000012", product, "RLM-1", "6205", "Kutulu", 5, "Adet")] : [],
            });
        }

        public async Task<string> OpenAsync()
        {
            root = await Screen.ShowAsync<CountPage>(new() { [nameof(CountPage.Id)] = Guid.NewGuid() });
            return await HtmlAsync();
        }

        public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
