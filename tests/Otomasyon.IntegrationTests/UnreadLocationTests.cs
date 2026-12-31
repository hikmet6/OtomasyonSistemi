using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Organization;
using Otomasyon.Web.Ui.Pages.Bins;
using Otomasyon.Web.Ui.Pages.Counts;
using Otomasyon.Web.Ui.Pages.Deliveries;
using Otomasyon.Web.Ui.Pages.Operations;
using Otomasyon.Web.Ui.Pages.Orders;
using Otomasyon.Web.Ui.Pages.Picking;
using Otomasyon.Web.Ui.Pages.Putaway;
using Otomasyon.Web.Ui.Pages.PutBacks;
using Otomasyon.Web.Ui.Pages.Receiving;
using Otomasyon.Web.Ui.Pages.Stock;
using Otomasyon.Web.Ui.Pages.Transfers;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Locations or shelves that could not be read are not the user's lack of one: the page says that the read failed and reads again
/// at a press; "no location" is said only of an empty answer (SOLID-11 web-a).
/// </summary>
public sealed class UnreadLocationTests
{
    private const string Locations = "Lokasyonlar okunamadı: Bağlantı yok.";
    private const string Shelves = "Raflar okunamadı: Bağlantı yok.";
    private const string Again = "Yeniden dene";

    private static readonly Guid Depot = Guid.NewGuid();
    private static readonly Guid Shop = Guid.NewGuid();

    public static TheoryData<Type> OperationPages =>
    [
        typeof(StockEntryPage), typeof(StockExitPage), typeof(StockMovePage), typeof(ConditionChangePage), typeof(DamagedPage), typeof(QuickOperationPage),
        typeof(NewOrderPage), typeof(CounterFetchPage),
    ];

    [Theory]
    [MemberData(nameof(OperationPages))]
    public async Task Locations_that_could_not_be_read_are_said_so_and_read_again(Type page)
    {
        await using var office = new Office { LocationsFail = true };
        var html = await office.OpenAsync(page);
        Assert.Equal((1, false), (Times(Locations, html), SaysThereIsNone(html)));
        Assert.DoesNotContain(office.Screen.Parts<MudSelect<Guid?>>(), s => s.Label == "Lokasyon");

        await office.Screen.ClickAsync(Again); // still no answer
        Assert.Equal(1, Times(Locations, await office.HtmlAsync()));

        office.LocationsFail = false;
        await office.Screen.ClickAsync(Again);

        html = await office.HtmlAsync();
        Assert.DoesNotContain("okunamadı", html, StringComparison.Ordinal);
        Assert.Empty(office.Screen.Buttons(Again));
        Assert.Equal(Depot, office.Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").GetState(s => s.Value));
    }

    /// <summary>What was read and is empty is still said as it is, and there is nothing to try again.</summary>
    [Theory]
    [MemberData(nameof(OperationPages))]
    public async Task A_user_without_a_location_is_told_so(Type page)
    {
        await using var office = new Office { Seen = [] };
        var html = await office.OpenAsync(page);
        Assert.Contains("İşlem yapabileceğiniz bir lokasyon yok. Lokasyon erişimini yöneticiden isteyin.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("okunamadı", html, StringComparison.Ordinal);
        Assert.Empty(office.Screen.Buttons(Again));
    }

    [Theory]
    [MemberData(nameof(OperationPages))]
    public async Task Shelves_that_could_not_be_read_are_said_so_and_read_again(Type page)
    {
        await using var office = new Office { ShelvesFail = true };
        var html = await office.OpenAsync(page);
        Assert.Equal((1, false), (Times(Shelves, html), SaysThereIsNone(html)));

        office.ShelvesFail = false;
        await office.Screen.ClickAsync(Again);

        Assert.DoesNotContain("okunamadı", await office.HtmlAsync(), StringComparison.Ordinal);
        Assert.Empty(office.Screen.Buttons(Again));
    }

    /// <summary>What was typed before the shelves were read again stays: the location is the same.</summary>
    [Fact]
    public async Task Shelves_read_again_leave_the_form_as_it_is()
    {
        await using var office = new Office { ShelvesFail = true };
        await office.OpenAsync(typeof(StockMovePage));
        await office.Screen.TypeAsync("Not", "üst kat");
        office.ShelvesFail = false;

        await office.Screen.ClickAsync(Again);

        Assert.Equal("üst kat", office.Screen.Parts<MudTextField<string>>().Single(b => b.Label == "Not").GetState(b => b.Value));
    }

    /// <summary>Whether Ayrılanlar is open is not known without the shelves: it is not said to be closed, and the server decides.</summary>
    [Fact]
    public async Task Without_the_shelves_the_reserved_area_is_not_called_closed()
    {
        await using var office = new Office { ShelvesFail = true };
        Assert.DoesNotContain("alanı kapalı", await office.OpenAsync(typeof(StockExitPage)), StringComparison.Ordinal);
        Assert.All(office.Screen.Parts<MudTabPanel>(), tab => Assert.False(tab.Disabled));

        office.ShelvesFail = false;
        await office.Screen.ClickAsync(Again);
        Assert.Contains(office.Screen.Parts<MudTabPanel>(), tab => tab.Disabled); // read, and it is closed
    }

    /// <summary>A shelf's label tells its location; without the list nobody knows whether the user may operate there.</summary>
    [Fact]
    public async Task A_scanned_shelf_is_not_refused_as_forbidden_without_the_locations()
    {
        await using var office = new Office { LocationsFail = true };
        await office.OpenAsync(typeof(QuickOperationPage));
        await office.Screen.TypeAsync("Raf kodu ya da etiket", "B:DEPO:AA01");
        await office.Screen.RunAsync(() => office.Screen.Parts<MudTextField<string>>().Single(b => b.Label == "Raf kodu ya da etiket").OnAdornmentClick.InvokeAsync(new()));

        var html = await office.HtmlAsync();
        Assert.DoesNotContain("yetkiniz yok", html, StringComparison.Ordinal);
        Assert.Equal(2, Times(Locations, html)); // above, and under the box
    }

    /// <summary>"Depodan getir" was opened for a sender; it is still the one once the locations are there.</summary>
    [Fact]
    public async Task The_sender_of_the_address_is_chosen_once_the_locations_are_read()
    {
        await using var office = new Office { LocationsFail = true };
        office.Navigation.NavigateTo($"/depodan-getir?gonderen={Shop}");
        Assert.DoesNotContain("başka lokasyon yok", await office.OpenAsync(typeof(CounterFetchPage)), StringComparison.Ordinal);

        office.LocationsFail = false;
        await office.Screen.ClickAsync(Again);

        Assert.Equal(Shop, office.Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Nereden").GetState(s => s.Value));
    }

    [Theory]
    [InlineData(typeof(BinQueryPage))]
    [InlineData(typeof(BinsPage))]
    public async Task The_shelf_pages_do_not_take_an_unread_list_for_none(Type page)
    {
        await using var office = new Office { LocationsFail = true, Seen = [new(Depot, "DEPO", "Depo", true, 1, 1)] };
        var html = await office.OpenAsync(page);
        Assert.Equal((1, false), (Times(Locations, html), SaysThereIsNone(html)));

        office.LocationsFail = false;
        await office.Screen.ClickAsync(Again);
        html = await office.HtmlAsync();
        Assert.Equal((0, false), (Times("okunamadı", html), SaysThereIsNone(html)));
        Assert.Equal(Depot, office.Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").GetState(s => s.Value));

        await using var without = new Office { Seen = [] };
        Assert.Contains("Raflarını görebileceğiniz bir lokasyon yok.", await without.OpenAsync(page), StringComparison.Ordinal);
    }

    /// <summary>The pages that open a list or a transfer choose their location themselves: they read again too, and go on from there.</summary>
    [Theory]
    [InlineData(typeof(NewPutawayPage), "Lokasyon")]
    [InlineData(typeof(NewTransferPage), "Gönderen lokasyon")]
    [InlineData(typeof(ReplenishmentPage), "Gönderen")]
    public async Task The_forms_of_a_new_list_read_the_locations_again(Type page, string box)
    {
        await using var office = new Office { LocationsFail = true };
        var html = await office.OpenAsync(page);
        Assert.Equal((1, false), (Times(Locations, html), SaysThereIsNone(html)));
        Assert.DoesNotContain("mal yok", html, StringComparison.Ordinal);
        Assert.DoesNotContain(ReplenishmentTexts.Nothing, html, StringComparison.Ordinal);

        await office.Screen.ClickAsync(Again); // still no answer
        Assert.Equal(1, Times(Locations, await office.HtmlAsync()));

        office.LocationsFail = false;
        await office.Screen.ClickAsync(Again);
        html = await office.HtmlAsync();
        Assert.Equal((0, false), (Times("okunamadı", html), SaysThereIsNone(html)));
        Assert.Empty(office.Screen.Buttons(Again));
        Assert.Equal(Depot, office.Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == box).GetState(s => s.Value));
    }

    /// <summary>The products of a new transfer are typed before the locations it may go to are known: they stay.</summary>
    [Fact]
    public async Task A_new_transfer_keeps_its_goods_when_the_locations_are_read_again()
    {
        await using var office = new Office { PlacesFail = true };
        await office.OpenAsync(typeof(NewTransferPage));
        await office.Screen.RunAsync(() => office.Screen.Parts<ProductPicker>().Single().ValueChanged.InvokeAsync(
            new ProductStockForm(Guid.NewGuid(), "RLM-1", "6205", true, Guid.NewGuid(), "Adet", false, [], true, false)));
        await office.Screen.TypeAsync("Miktar", "10");
        await office.Screen.TypeAsync("Not", "acele");
        office.PlacesFail = false;
        await office.Screen.ClickAsync(Again);

        Assert.Equal(10m, office.Screen.Parts<QuantityField>().Single().Quantity);
        Assert.Equal("acele", office.Screen.Parts<MudTextField<string>>().Single(b => b.Label == "Not").GetState(b => b.Value));
        Assert.Equal([Depot, Shop], office.Screen.Parts<MudSelect<Guid?>>().Select(s => s.GetState(x => x.Value)!.Value));
        Assert.False(office.Screen.Button("Transferi aç").Disabled);
    }

    [Fact]
    public async Task Shelves_that_could_not_be_read_are_not_called_none()
    {
        await using var office = new Office { ShelvesFail = true };
        var html = await office.OpenAsync(typeof(BinsPage));
        Assert.Contains("Bağlantı yok.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Bu lokasyonda raf yok.", html, StringComparison.Ordinal);

        office.ShelvesFail = false;
        await office.Screen.ClickAsync(Again);
        html = await office.HtmlAsync();
        Assert.DoesNotContain("Bağlantı yok.", html, StringComparison.Ordinal);
        Assert.Contains("Bu lokasyonda raf yok.", html, StringComparison.Ordinal);
    }

    /// <summary>Raf Sayımı asks for a location the user may operate at: with none to choose from it says why.</summary>
    [Fact]
    public async Task The_counts_page_says_why_there_is_no_location_to_choose()
    {
        await using var office = new Office { LocationsFail = true };
        Assert.Contains("Lokasyonlar okunamadı, seçilemiyor: Bağlantı yok.", await office.OpenAsync(typeof(CountsPage)), StringComparison.Ordinal);

        await using var read = new Office();
        Assert.DoesNotContain("okunamadı", await read.OpenAsync(typeof(CountsPage)), StringComparison.Ordinal);
    }

    /// <summary>A list whose location filter has nothing to choose from says why; the list itself is of every location then.</summary>
    [Theory]
    [InlineData(typeof(CountDifferencesPage))]
    [InlineData(typeof(MissingPage))]
    [InlineData(typeof(DeliveryNotesPage))]
    [InlineData(typeof(DistributionListsPage))]
    [InlineData(typeof(OutgoingPage))]
    [InlineData(typeof(OrdersPage))]
    [InlineData(typeof(PickListsPage))]
    [InlineData(typeof(PutawayListsPage))]
    [InlineData(typeof(PutBackPage))]
    [InlineData(typeof(DiscrepanciesPage))]
    [InlineData(typeof(ReceiptsPage))]
    [InlineData(typeof(TransfersPage))]
    [InlineData(typeof(MinMaxPage))]
    public async Task A_list_says_why_its_location_filter_is_empty(Type page)
    {
        foreach (var fails in new[] { true, false })
        {
            await using var screen = ComponentRenderer.CreateFor(
                [InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsDeliver, InventoryPermissions.StockView, InventoryPermissions.ReceivingView, TransferPermissions.View,
                 PutawayPermissions.View, PickListPermissions.Execute, InventoryPermissions.CountsView, InventoryPermissions.BinsView, TransferPermissions.Create],
                services =>
                {
                    services.AddSingleton<NavigationManager>(new TransferScreenTests.Navigation());
                    services.AddSupplyValueFromQueryProvider();
                    services.AddSingleton<ILiveTransport>(new FakeLiveTransport());
                    Unanswered<IInventoryClient>();
                    Unanswered<IStockClient>();
                    Unanswered<IStockOperationsClient>();
                    Unanswered<ICountsClient>();
                    Unanswered<ICountRoundsClient>();
                    Unanswered<IDeliveryNotesClient>();
                    Unanswered<IDistributionListsClient>();
                    Unanswered<IOrdersClient>();
                    Unanswered<IPickingClient>();
                    Unanswered<IPutawayClient>();
                    Unanswered<IPutBackClient>();
                    Unanswered<IReceiptsClient>();
                    Unanswered<ITransfersClient>();
                    Unanswered<IReplenishmentClient>();
                    Unanswered<IOrganizationClient>();
                    Unanswered<ICatalogClient>();
                    Unanswered<IPartiesClient>();
                    services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["Cihaz yok."]))));
                    services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
                    services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));

                    void Unanswered<T>() where T : class => services.AddSingleton(NoServer<T>(fails));
                });
            var root = await (Task<HtmlRootComponent>)typeof(ComponentRenderer).GetMethod(nameof(ComponentRenderer.ShowAsync))!.MakeGenericMethod(page)
                .Invoke(screen, [new Dictionary<string, object?>()])!;

            Assert.Equal(fails ? 1 : 0, Times(Locations, await screen.HtmlAsync(root)));
        }
    }

    /// <summary>A client nothing answers, except the locations when <paramref name="locationsFail"/> is not set.</summary>
    private static T NoServer<T>(bool locationsFail) where T : class => Fake.Of<T>((name, _) => Task.FromResult(
        !locationsFail && name == nameof(IInventoryClient.GetBinBranchesAsync) ? ApiResult<IReadOnlyList<BinBranchSummary>>.Success([])
        : !locationsFail && name == nameof(IStockClient.GetStockBranchesAsync) ? ApiResult<IReadOnlyList<StockBranchSummary>>.Success([])
        : typeof(T).GetMethod(name)!.ReturnType.GetGenericArguments()[0].GetMethod(nameof(ApiResult.Failed), [typeof(IEnumerable<string>)])!.Invoke(null, [new[] { "Bağlantı yok." }])!));

    private static bool SaysThereIsNone(string html) => html.Contains("lokasyon yok", StringComparison.Ordinal);

    private static int Times(string text, string html) => html.Split(text).Length - 1;

    /// <summary>A location with its Ayrılanlar closed and one only to look at, for a user who may do everything the pages ask for.</summary>
    private sealed class Office : IAsyncDisposable
    {
        private static readonly BinInfo Shelf = new(Guid.NewGuid(), Depot, "DEPO", BinKind.Shelf, "AA01", null, true, true);
        private static readonly BinInfo Damaged = new(Guid.NewGuid(), Depot, "DEPO", BinKind.Damaged, BinAreas.DamagedCode, null, true, true);

        private HtmlRootComponent root;

        public Office() => Screen = ComponentRenderer.CreateFor(
            [
                InventoryPermissions.StockEntryCreate, InventoryPermissions.StockEntryAdjust, InventoryPermissions.StockExitSell, InventoryPermissions.ReservationsCreate,
                InventoryPermissions.StockMoveMove, InventoryPermissions.StockConditionChange, InventoryPermissions.DamagedMark, InventoryPermissions.StockView,
                InventoryPermissions.BinsView, InventoryPermissions.CountsView, InventoryPermissions.CountsPerform, PutawayPermissions.Perform, TransferPermissions.Create,
            ],
            services =>
            {
                services.AddSingleton<NavigationManager>(Navigation);
                services.AddSupplyValueFromQueryProvider();
                services.AddSingleton<ILiveTransport>(new FakeLiveTransport());
                services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => Task.FromResult<object>(name switch
                {
                    nameof(IInventoryClient.GetBinBranchesAsync) => LocationsFail ? Unread<IReadOnlyList<BinBranchSummary>>() : Of(Seen),
                    nameof(IInventoryClient.GetBinsAsync) => ShelvesFail ? Unread<IReadOnlyList<BinInfo>>() : Of<IReadOnlyList<BinInfo>>([Damaged]),
                    nameof(IInventoryClient.GetStorageConditionsAsync) => Of<IReadOnlyList<StorageConditionInfo>>([]),
                    nameof(IInventoryClient.ResolveBinAsync) => Of(Shelf),
                    _ => throw new NotSupportedException(name),
                })));
                services.AddSingleton(Fake.Of<IStockOperationsClient>((name, _) => name == nameof(IStockOperationsClient.GetReasonsAsync)
                    ? Task.FromResult<object>(Of<IReadOnlyList<StockReasonInfo>>([])) : throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IStockClient>((name, _) => Task.FromResult<object>(name switch
                {
                    nameof(IStockClient.GetBinContentsAsync) => Of(new BinContents(Damaged, 0, [])),
                    nameof(IStockClient.GetStockBranchesAsync) => LocationsFail ? Unread<IReadOnlyList<StockBranchSummary>>()
                        : Of<IReadOnlyList<StockBranchSummary>>([new(Depot, "DEPO", "Depo") { CanOperate = true, IsWarehouse = true }, new(Shop, "MGZ", "Mağaza")]),
                    _ => throw new NotSupportedException(name),
                })));
                services.AddSingleton(Fake.Of<IOrganizationClient>((_, _) => Task.FromResult<object>(PlacesFail ? Unread<IReadOnlyList<BranchInfo>>()
                    : Of<IReadOnlyList<BranchInfo>>([new(Depot, "DEPO", "Depo", BranchType.Warehouse, [], false), new(Shop, "MGZ", "Mağaza", BranchType.Store, [], false)]))));
                services.AddSingleton(Fake.Of<IPutawayClient>((name, _) => name == nameof(IPutawayClient.GetIncomingAsync)
                    ? Task.FromResult<object>(Of(new IncomingGoods(Depot, "DEPO", DocumentRef.None, []))) : throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IReplenishmentClient>((name, _) => name == nameof(IReplenishmentClient.GetSuggestionsAsync)
                    ? Task.FromResult<object>(Of(new ReplenishmentList([], 0, 0))) : throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<ITransfersClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<ICountsClient>((name, _) => Task.FromResult<object>(name switch
                {
                    nameof(ICountsClient.ListAsync) => Of(new CountList(0, [])),
                    nameof(ICountsClient.GetSummaryAsync) => Of(new CountSummary(0, 0, 0, true)),
                    _ => throw new NotSupportedException(name),
                })));
                services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => name == nameof(IPartiesClient.GetRetailAsync)
                    ? Task.FromResult<object>(ApiResult<PartyListItem>.Failed(["Bulunamadı."])) : throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<ICatalogClient>((name, _) => name == nameof(ICatalogClient.GetUnitsAsync)
                    ? Task.FromResult<object>(Of<IReadOnlyList<Modules.Catalog.Contracts.UnitSummary>>([])) : throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["Cihaz yok."]))));
                services.AddSingleton(Fake.Of<IOrdersClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
            });

        public ComponentRenderer Screen { get; }

        public TransferScreenTests.Navigation Navigation { get; } = new();

        public bool LocationsFail { get; set; }

        public bool ShelvesFail { get; set; }

        /// <summary>The locations a transfer may go to are not read; those of the user are.</summary>
        public bool PlacesFail { get; set; }

        public IReadOnlyList<BinBranchSummary> Seen { get; init; } = [new(Depot, "DEPO", "Depo", true, 1, 1), new(Shop, "MGZ", "Mağaza", false, 1, 1)];

        public async Task<string> OpenAsync(Type page)
        {
            // The renderer shows a page by its type; which one it is comes from the test's row.
            root = await (Task<HtmlRootComponent>)typeof(ComponentRenderer).GetMethod(nameof(ComponentRenderer.ShowAsync))!.MakeGenericMethod(page)
                .Invoke(Screen, [new Dictionary<string, object?>()])!;
            return await HtmlAsync();
        }

        public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

        private static ApiResult<T> Of<T>(T value) => ApiResult<T>.Success(value);

        private static ApiResult<T> Unread<T>() => ApiResult<T>.Failed(["Bağlantı yok."]);

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
