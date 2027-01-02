using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Organization;
using Otomasyon.Web.Ui.Pages.Bins;
using Otomasyon.Web.Ui.Pages.Counts;
using Otomasyon.Web.Ui.Pages.Deliveries;
using Otomasyon.Web.Ui.Pages.Orders;
using Otomasyon.Web.Ui.Pages.Putaway;
using Otomasyon.Web.Ui.Pages.Stock;
using Otomasyon.Web.Ui.Pages.Transfers;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// An answer that comes after its page was left (T2-06, P-4): the user is somewhere else by then, so the page neither moves
/// them, nor opens a window, nor speaks. Every page that goes somewhere, or opens a window, when an answer comes is here.
/// </summary>
public sealed class LeftPageTests
{
    private static readonly Guid Depo = Guid.NewGuid();
    private static readonly Guid Magaza = Guid.NewGuid();
    private static readonly Guid Document = Guid.NewGuid();
    private static readonly Guid Product = Guid.NewGuid();
    private static readonly Guid Condition = Guid.NewGuid();
    private static readonly UncountedBin Next = new(Guid.NewGuid(), "AA02", true, null, null, null);

    public static TheoryData<bool> Answers => [true, false];

    [Theory]
    [MemberData(nameof(Answers))]
    public async Task A_new_transfer(bool written)
    {
        await using var place = new Place(written) { Holds = nameof(ITransfersClient.OpenAsync) };
        await place.ShowAsync<NewTransferPage>();
        await place.Screen.RunAsync(() => place.Screen.Parts<ProductPicker>().Single().ValueChanged.InvokeAsync(
            new ProductStockForm(Product, "RLM-1", "6205", true, Guid.NewGuid(), "Adet", false, [], true, false)));
        await place.Screen.TypeAsync("Miktar", "10");
        await place.LeftAsync<NewTransferPage>("Transferi aç");
    }

    [Theory]
    [MemberData(nameof(Answers))]
    public async Task The_pick_list_of_a_transfer(bool written)
    {
        await using var place = new Place(written) { Holds = nameof(IPickingClient.OpenAsync) };
        await place.ShowAsync<TransferDetailPage>(new() { [nameof(TransferDetailPage.Id)] = Document });
        await place.LeftAsync<TransferDetailPage>("Toplama listesi aç");
    }

    [Theory]
    [MemberData(nameof(Answers))]
    public async Task A_step_of_a_transfer(bool written)
    {
        await using var place = new Place(written);
        await place.ShowAsync<TransferDetailPage>(new() { [nameof(TransferDetailPage.Id)] = Document });
        place.Holds = nameof(ITransfersClient.GetAsync);
        await place.LeftAsync<TransferDetailPage>("Araç çıktı");
    }

    /// <summary>The page stays when the address goes to another transfer: what was asked for the first one is not the second's.</summary>
    [Theory]
    [InlineData("Toplama listesi aç", nameof(IPickingClient.OpenAsync))]
    [InlineData("Araç çıktı", nameof(ITransfersClient.GetAsync))]
    public async Task A_transfer_left_for_another_one(string button, string holds)
    {
        await using var place = new Place(written: true);
        await place.ShowAsync<TransferDetailPage>(new() { [nameof(TransferDetailPage.Id)] = Document });
        place.Holds = holds;
        await place.PressAsync(button);
        place.Holds = null;
        await place.Screen.RunAsync(() => place.Screen.Root<TransferDetailPage>().SetParametersAsync(
            ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(TransferDetailPage.Id)] = Guid.NewGuid() })));
        await place.NothingComesAsync();
    }

    [Theory]
    [MemberData(nameof(Answers))]
    public async Task The_vehicle_of_a_transfer_in_Gidecekler(bool written)
    {
        await using var place = new Place(written) { Holds = nameof(ITransfersClient.GetAsync) };
        await place.ShowAsync<OutgoingTransfers>(new() { [nameof(OutgoingTransfers.MaySend)] = (Func<Guid, bool>)(_ => true) });
        await place.LeftAsync<OutgoingTransfers>("Araç çıktı");
    }

    [Theory]
    [MemberData(nameof(Answers))]
    public async Task The_delivery_of_an_order_in_Gidecekler(bool written)
    {
        await using var place = new Place(written);
        await place.ShowAsync<OutgoingPage>();
        place.Holds = nameof(IOrdersClient.GetAsync);
        await place.LeftAsync<OutgoingPage>("Teslim et");
    }

    [Theory]
    [InlineData("Toplama listesi aç", nameof(IPickingClient.OpenAsync), true)]
    [InlineData("Toplama listesi aç", nameof(IPickingClient.OpenAsync), false)]
    [InlineData("Teslim al ve teslim et", nameof(ITransfersClient.GetAsync), true)]
    [InlineData("Teslim al ve teslim et", nameof(ITransfersClient.GetAsync), false)]
    [InlineData("Tahsis et", nameof(IOrdersClient.AllocateAsync), true)]
    [InlineData("Tahsis et", nameof(IOrdersClient.AllocateAsync), false)]
    public async Task An_order(string button, string holds, bool written)
    {
        await using var place = new Place(written);
        await place.ShowAsync<OrderDetailPage>(new() { [nameof(OrderDetailPage.Id)] = Document });
        place.Holds = holds;
        await place.LeftAsync<OrderDetailPage>(button);
    }

    [Theory]
    [MemberData(nameof(Answers))]
    public async Task A_new_order(bool written)
    {
        await using var place = new Place(written) { Holds = nameof(IOrdersClient.CreateAsync) };
        await place.ShowAsync<NewOrderPage>();
        await place.Screen.RunAsync(() => place.Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").ValueChanged.InvokeAsync(Depo));
        await place.LeftAsync<NewOrderPage>("Siparişi kaydet");
    }

    [Theory]
    [MemberData(nameof(Answers))]
    public async Task Goods_asked_for_at_the_counter(bool written)
    {
        await using var place = new Place(written) { Holds = nameof(IOrdersClient.CreateAsync), Start = $"depodan-getir?urun={Product}&miktar=3" };
        await place.ShowAsync<CounterFetchPage>();
        await place.Screen.RunAsync(() => place.Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").ValueChanged.InvokeAsync(Magaza));
        await place.LeftAsync<CounterFetchPage>("Depodan iste");
    }

    [Theory]
    [MemberData(nameof(Answers))]
    public async Task A_new_putaway_list(bool written)
    {
        await using var place = new Place(written) { Holds = nameof(IPutawayClient.OpenAsync) };
        await place.ShowAsync<NewPutawayPage>();
        await place.Screen.RunAsync(() => place.Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").ValueChanged.InvokeAsync(Depo));
        await place.LeftAsync<NewPutawayPage>("Listeyi aç");
    }

    [Theory]
    [InlineData(nameof(ICountsClient.GetUncountedAsync), true)]
    [InlineData(nameof(ICountsClient.GetUncountedAsync), false)]
    [InlineData(nameof(ICountsClient.StartAsync), true)]
    [InlineData(nameof(ICountsClient.StartAsync), false)]
    public async Task The_next_shelf_of_a_count(string holds, bool written)
    {
        await using var place = new Place(written);
        await place.ShowAsync<CountPage>(new() { [nameof(CountPage.Id)] = Document });
        await place.Screen.ClickAsync("Sayımı bitir (0)");
        place.Holds = holds;
        await place.LeftAsync<CountPage>("Sonraki raf");
    }

    /// <summary>T2-10: while a full count goes on, the next place of it is looked for.</summary>
    [Theory]
    [MemberData(nameof(Answers))]
    public async Task The_next_place_of_a_full_count(bool written)
    {
        await using var place = new Place(written) { FullCount = true };
        await place.ShowAsync<CountPage>(new() { [nameof(CountPage.Id)] = Document });
        await place.Screen.ClickAsync("Sayımı bitir (0)");
        place.Holds = nameof(ICountRoundsClient.GetAsync);
        await place.LeftAsync<CountPage>("Sonraki raf");
    }

    [Theory]
    [InlineData("Sıradaki raf: AA02", nameof(ICountsClient.StartAsync), true)]
    [InlineData("Sıradaki raf: AA02", nameof(ICountsClient.StartAsync), false)]
    [InlineData("Tam sayımı bitir", nameof(ICountRoundsClient.CloseAsync), true)]
    [InlineData("Tam sayımı bitir", nameof(ICountRoundsClient.CloseAsync), false)]
    public async Task A_full_count(string button, string holds, bool written)
    {
        await using var place = new Place(written) { FullCount = true };
        await place.ShowAsync<CountRoundDetailPage>(new() { [nameof(CountRoundDetailPage.Id)] = Document });
        place.Holds = holds;
        await place.LeftAsync<CountRoundDetailPage>(button);
    }

    [Theory]
    [MemberData(nameof(Answers))]
    public async Task A_count_started_from_a_task(bool written)
    {
        await using var place = new Place(written) { Holds = nameof(ICountsClient.StartAsync), Start = "sayim?sekme=gorev" };
        await place.ShowAsync<CountsPage>();
        await place.LeftAsync<CountsPage>("Sayıma başla");
    }

    [Fact]
    public async Task A_code_typed_in_the_product_search()
    {
        await using var place = new Place(written: true) { Holds = nameof(ISearchClient.ResolveAsync) };
        await place.ShowAsync<ProductSearchPage>();
        await place.LeftAsync<ProductSearchPage>(() => place.Screen.RunAsync(() => place.Screen.Parts<ProductSearchBox>().Single().OnEnter.InvokeAsync("AA02")));
    }

    /// <summary>Raflar writes the location it opened with into the address: when that is read first, and when it is read again.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_shelves_still_waiting_for_their_locations(bool again)
    {
        const string read = nameof(IInventoryClient.GetBinBranchesAsync);
        await using var place = new Place(written: true) { Start = "raflar", Fails = again ? read : null, Holds = again ? null : read };
        if (!again)
        {
            await place.LeftAsync<BinsPage>(() => place.ShowAsync<BinsPage>());
            return;
        }

        await place.ShowAsync<BinsPage>();
        (place.Fails, place.Holds) = (null, read);
        await place.LeftAsync<BinsPage>("Yeniden dene");
    }

    /// <summary>The code of the search bar above (?ac=1) is looked up once the page has read its lists.</summary>
    [Fact]
    public async Task A_code_the_product_search_was_opened_with()
    {
        await using var place = new Place(written: true) { Start = "urun-ara?q=B%3ADEPO%3AAA02&ac=1", Holds = nameof(ICatalogClient.GetUnitsAsync) };
        await place.LeftAsync<ProductSearchPage>(() => place.ShowAsync<ProductSearchPage>());
    }

    /// <summary>The server behind the pages; the call named <see cref="Holds"/> waits until the page was left.</summary>
    private sealed class Place : IAsyncDisposable
    {
        private readonly TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource answers = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Navigation navigation = new();
        private readonly bool written;
        private readonly List<string> windows = [];
        private Task pressed = Task.CompletedTask;
        private bool finished;

        public Place(bool written)
        {
            this.written = written;
            Screen = ComponentRenderer.CreateFor(
                [TransferPermissions.View, TransferPermissions.Create, TransferPermissions.Receive, PickListPermissions.Execute, PutawayPermissions.Perform,
                 InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCreate, InventoryPermissions.ReservationsDeliver,
                 InventoryPermissions.CountsPerform, InventoryPermissions.CountsView, InventoryPermissions.CountsApprove, InventoryPermissions.BinsView],
                services =>
                {
                    services.AddSingleton<NavigationManager>(navigation);
                    services.AddSupplyValueFromQueryProvider();
                    Add<ITransfersClient>(services);
                    Add<IPickingClient>(services);
                    Add<IOrdersClient>(services);
                    Add<IDistributionListsClient>(services);
                    Add<IPutawayClient>(services);
                    Add<ICountsClient>(services);
                    Add<ICountRoundsClient>(services);
                    Add<IInventoryClient>(services);
                    Add<ISearchClient>(services);
                    Add<IOrganizationClient>(services);
                    Add<ICatalogClient>(services);
                    Add<IStockClient>(services);
                    Add<IStockOperationsClient>(services);
                    Add<IPartiesClient>(services);
                    Add<IExcelClient>(services);
                    Add<IFileDownloader>(services);
                    services.AddSingleton(Fake.Of<IDialogService>((name, args) =>
                    {
                        if (name == nameof(IDialogService.ShowMessageBoxAsync))
                        {
                            return Task.FromResult<object>(true);
                        }

                        windows.Add((string)args[0]!);
                        finished |= (string)args[0]! == "Sayımı bitir";
                        return Task.FromResult<object>(Fake.Of<IDialogReference>((_, _) => Task.FromResult<object>(DialogResult.Ok(new SubmitCountResult(CountStatus.Approved)))));
                    }));
                });
        }

        public ComponentRenderer Screen { get; }

        public string? Holds { get; set; }

        /// <summary>The call that is refused at once.</summary>
        public string? Fails { get; set; }

        /// <summary>A full count goes on at the location, with one place left.</summary>
        public bool FullCount { get; init; }

        public string Start { init => navigation.NavigateTo(value); }

        private void Add<T>(IServiceCollection services) where T : class => services.AddSingleton(Fake.Of<T>(async (name, args) =>
        {
            if (name == Holds)
            {
                asked.TrySetResult();
                await answers.Task;
                return Reply<T>(name, args, written);
            }

            return Reply<T>(name, args, name != Fails);
        }));

        private object Reply<T>(string name, object?[] args, bool succeeds) =>
            typeof(T) == typeof(ICountRoundsClient) ? FullCounts(name, succeeds)
            : typeof(T) == typeof(ICountsClient) ? Counts(name, args, succeeds)
            : Answer(typeof(T), name, args, succeeds);

        public Task ShowAsync<T>(Dictionary<string, object?>? parameters = null) where T : IComponent => Screen.ShowAsync<T>(parameters ?? []);

        public Task LeftAsync<T>(string button) where T : IComponent => LeftAsync<T>(() => Screen.ClickAsync(button));

        /// <summary>Presses, leaves while the server is still at it, and lets it answer.</summary>
        public async Task LeftAsync<T>(Func<Task> press) where T : IComponent
        {
            await PressAsync(press);
            await Screen.LeaveAsync<T>();
            await NothingComesAsync();
        }

        public Task PressAsync(string button) => PressAsync(() => Screen.ClickAsync(button));

        private async Task PressAsync(Func<Task> press)
        {
            windows.Clear();
            pressed = press();
            await asked.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        }

        public async Task NothingComesAsync()
        {
            navigation.NavigateTo("baska-sayfa");
            answers.SetResult();
            await pressed.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

            Assert.Equal("https://localhost/baska-sayfa", navigation.Uri);
            Assert.Empty(windows);
            Assert.Empty(Screen.Service<ISnackbar>().ShownSnackbars.Select(s => s.Message));
        }

        /// <summary>The count finished on its page stands as finished from then on.</summary>
        private object Counts(string name, object?[] args, bool succeeds) =>
            finished && succeeds && name == nameof(ICountsClient.GetAsync) && Answer(typeof(ICountsClient), name, args, true) is ApiResult<CountDetail> { Value: { } count }
                ? ApiResult<CountDetail>.Success(count with { Header = count.Header with { Status = CountStatus.Approved } })
                : Answer(typeof(ICountsClient), name, args, succeeds);

        private object FullCounts(string name, bool succeeds)
        {
            var round = new CountRoundItem(Document, "TS-000004", Depo, "DEPO", default, "Ayşe", null, null, null, 1, 0);
            return name == nameof(ICountRoundsClient.ListAsync)
                ? succeeds ? ApiResult<CountRoundPage>.Success(FullCount ? new(1, [round]) : new(0, [])) : ApiResult<CountRoundPage>.Failed(["Sunucu kabul etmedi."])
                : succeeds ? ApiResult<CountRoundDetail>.Success(new(round, "Depo", [new(Next.BinId, Next.Code, BinKind.Shelf, CountRoundPlaceState.NotCounted, null, null, null)]) { CanOperate = true })
                : ApiResult<CountRoundDetail>.Failed(["Sunucu kabul etmedi."]);
        }

        private static object Answer(Type client, string name, object?[] args, bool succeeds)
        {
            return (client.Name, name) switch
            {
                (nameof(ITransfersClient), nameof(ITransfersClient.OpenAsync) or nameof(ITransfersClient.GetAsync)) => Of(Transfer(name == nameof(ITransfersClient.GetAsync) ? (Guid)args[0]! : Document)),
                (nameof(ITransfersClient), nameof(ITransfersClient.ListOutgoingAsync)) => Of(new OutgoingTransferPage(1, [new(Document, "TR-000007", Depo, "DEPO", Magaza, "MGZ", 7, [])])),
                (nameof(IPickingClient), nameof(IPickingClient.OpenAsync)) => Of(new PickListDetail(new PickListItem(Guid.NewGuid(), "TL-000003", Depo, "DEPO",
                    new DocumentRef(DocumentKind.Transfer, Document), "TR-000007", "→ MGZ", null, OrderPriority.Normal, default, "Ayşe", true, null, null, null, 1, 10, 0, 10, null), [], true)),
                (nameof(IOrdersClient), nameof(IOrdersClient.GetAsync)) => Of(Order),
                (nameof(IOrdersClient), nameof(IOrdersClient.CreateAsync) or nameof(IOrdersClient.AllocateAsync)) => Of(new OrderOperationResult(Order, null)),
                (nameof(IOrdersClient), nameof(IOrdersClient.ListOutgoingAsync)) => Of(new OutgoingOrderPage(1,
                    [new(Document, "MS-000042", CustomerOrderType.Order, Depo, "DEPO", Guid.NewGuid(), "Çelik Makina", OrderPriority.Normal, null, 3, 0, [])])),
                (nameof(IPutawayClient), nameof(IPutawayClient.GetIncomingAsync)) => Of(new IncomingGoods(Depo, "DEPO", DocumentRef.None,
                    [new(Product, "RLM-1", "6205", Guid.NewGuid(), "Adet", Condition, "Kutulu", 5, 0, 5, null, null)])),
                (nameof(IPutawayClient), nameof(IPutawayClient.OpenAsync)) => Of(new PutawayDetail(
                    new PutawayListItem(Guid.NewGuid(), "RL-000001", Depo, "DEPO", DocumentRef.None, default, null, true, null, null, null, 1, 5, 0, 5, null), [])),
                (nameof(ICountsClient), nameof(ICountsClient.GetAsync) or nameof(ICountsClient.StartAsync)) => Of(new CountDetail(
                    new CountListItem(Document, "SAY-000013", Depo, "DEPO", Guid.NewGuid(), "AA01", CountStatus.Counting, default, null, null, 0, false, null), null, [])),
                (nameof(ICountsClient), nameof(ICountsClient.GetSummaryAsync)) => Of(new CountSummary(1, 0, 0, LocksEntry: false, OpenTasks: 1, TasksToCount: 1)),
                (nameof(ICountsClient), nameof(ICountsClient.ListAsync)) => Of(new CountList(0, [])),
                (nameof(ICountsClient), nameof(ICountsClient.GetUncountedAsync)) => Of(new UncountedBinList(2, 1, [Next])),
                (nameof(ICountsClient), nameof(ICountsClient.GetTasksAsync)) => Of(new CountTaskList(1, [new(Guid.NewGuid(), Depo, "DEPO", Guid.NewGuid(), "AA01", default, "Ayşe", 1, ["6205"])])),
                (nameof(IInventoryClient), nameof(IInventoryClient.GetBinBranchesAsync)) => Of<IReadOnlyList<BinBranchSummary>>([new(Depo, "DEPO", "Depo", true, 2, 2), new(Magaza, "MGZ", "Mağaza", true, 2, 2)]),
                (nameof(IInventoryClient), nameof(IInventoryClient.GetStorageConditionsAsync)) => Of<IReadOnlyList<StorageConditionInfo>>([new(Condition, "Kutulu", 1, true, false, true)]),
                (nameof(IInventoryClient), nameof(IInventoryClient.GetBinsAsync)) => Of<IReadOnlyList<BinInfo>>([]),
                (nameof(IOrganizationClient), _) => Of<IReadOnlyList<BranchInfo>>([new(Depo, "DEPO", "Depo", BranchType.Warehouse, [], false), new(Magaza, "MGZ", "Mağaza", BranchType.Store, [], false)]),
                (nameof(ISearchClient), nameof(ISearchClient.GetCurrentDeviceAsync)) => ApiResult<CurrentDeviceResponse>.Failed(["Aygıt yok."]),
                (nameof(ISearchClient), nameof(ISearchClient.ResolveAsync)) => Of(new SearchResolveResult(SearchResolveKind.Bin, null, [], "DEPO", "AA02")),
                (nameof(ICatalogClient), nameof(ICatalogClient.GetUnitsAsync)) => Of<IReadOnlyList<UnitSummary>>([]),
                (nameof(IStockClient), nameof(IStockClient.GetStockBranchesAsync)) => Of<IReadOnlyList<StockBranchSummary>>([]),
                (nameof(IStockClient), nameof(IStockClient.GetProductStockAsync)) => Of(new ProductStockDetail(Product, new ProductStockLevels(Product, []), [])),
                (nameof(IStockOperationsClient), nameof(IStockOperationsClient.GetFormAsync)) => Of(new ProductStockForm(Product, "RLM-1", "6205", true, Guid.NewGuid(), "Adet", false, [], true, false)),
                (nameof(IPartiesClient), nameof(IPartiesClient.GetRetailAsync)) => ApiResult<Modules.Parties.Contracts.PartyListItem>.Failed(["Bulunamadı."]),
                _ => throw new NotSupportedException($"{client.Name}.{name}"),
            };

            object Of<T>(T value) => succeeds ? ApiResult<T>.Success(value) : ApiResult<T>.Failed(["Sunucu kabul etmedi."]);
        }

        private static OrderDetail Order => new(
            new OrderListItem(Document, "MS-000042", CustomerOrderType.Order, DocumentKind.CustomerOrder, Depo, "DEPO", Guid.NewGuid(), "C-1", "Çelik Makina", default, null, false, true, 1, null) { Version = [7] },
            [new OrderLine(Product, "RLM-1", "6205", Guid.NewGuid(), "Adet", 0, 0, 0, 0, null, null) { Quantity = 5, InOutgoing = 1, Allocated = 1, Free = 3, Waiting = 3 }])
        {
            Fetches = [new OrderFetch(Guid.NewGuid(), "TR-000008", Magaza, "MGZ", TransferStatus.OnTheWay, default, [new OrderFetchLine(Product, 1, 1)])],
        };

        private static TransferDetail Transfer(Guid id) => new(
            new TransferItem(id, "TR-000007", Depo, "DEPO", Magaza, "MGZ", TransferStatus.Preparing, null, default, "Ayşe", null, null, 1),
            [new TransferLineInfo(Product, "RLM-1", "6205", Guid.NewGuid(), "Adet", 10, 7, 0, 0, 0)], null, null, null)
        {
            Goods = [new TransferGoods(Product, "RLM-1", "6205", "Adet", false, Condition, "Kutulu", 7, 0, 0, 0)], CanSend = true, CanPick = true, CanReceive = true,
        };

        public ValueTask DisposeAsync() => Screen.DisposeAsync();

        private sealed class Navigation : NavigationManager
        {
            public Navigation() => Initialize("https://localhost/", "https://localhost/");

            protected override void NavigateToCore(string uri, NavigationOptions options) => Uri = ToAbsoluteUri(uri).AbsoluteUri;

            protected override void SetNavigationLockState(bool value)
            {
            }
        }
    }
}
