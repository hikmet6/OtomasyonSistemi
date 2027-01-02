using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Operations;
using Otomasyon.Web.Ui.Pages.Orders;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Preferences;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// From the moment another location is chosen on a form nothing is booked at the one before, however long the browser takes to keep the choice
/// or the server to send the shelves (SOLID-10). "Siparişe çevir" has its own test in <see cref="QuoteOrderScreenTests"/>.
/// </summary>
public sealed class ChosenLocationTests
{
    private const string ShelfBox = "Raf kodu ya da etiket";

    private static readonly Guid Depot = Guid.NewGuid();
    private static readonly Guid Shop = Guid.NewGuid();
    private static readonly Guid Kiosk = Guid.NewGuid();
    private static readonly Guid Condition = Guid.NewGuid();
    private static readonly BinInfo DepotShelf = Bin(Depot, BinKind.Shelf, "AA01");
    private static readonly BinInfo OtherDepotShelf = Bin(Depot, BinKind.Shelf, "AA02");
    private static readonly BinInfo ShopShelf = Bin(Shop, BinKind.Shelf, "AA01");
    private static readonly BinInfo[] Bins =
    [
        DepotShelf, OtherDepotShelf, Bin(Depot, BinKind.Reserved, BinAreas.ReservedCode), Bin(Depot, BinKind.Damaged, BinAreas.DamagedCode),
        ShopShelf, Bin(Shop, BinKind.Reserved, BinAreas.ReservedCode), Bin(Shop, BinKind.Damaged, BinAreas.DamagedCode),
    ];
    private static readonly ProductStockForm Product = new(Guid.NewGuid(), "RLM-1", "6205", true, Guid.NewGuid(), "Adet", false, [], true, false);

    /// <summary>How another location is chosen on Hızlı İşlem.</summary>
    public enum Way
    {
        Box,
        Label,

        /// <summary>A shelf that turns out to be elsewhere only once it was looked up: the codes of the locations are not what they were when the page read them.</summary>
        Found,
    }

    private static BinInfo Bin(Guid branch, BinKind kind, string code) => new(Guid.NewGuid(), branch, branch == Depot ? "DEPO" : "MGZ", kind, code, null, true, true);

    /// <summary>
    /// The browser never answers, refuses (a private window) or fails: the choice counts at once all the same, its shelves are read, and the next
    /// form starts there.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(typeof(JSException))]
    [InlineData(typeof(InvalidOperationException))]
    public async Task A_choice_counts_at_once_whatever_becomes_of_keeping_it(Type? failure)
    {
        await using var desk = new Desk();
        var session = desk.Session();
        await session.LoadAsync();
        Assert.Equal(Depot, session.Branch?.BranchId);
        var storing = new TaskCompletionSource();
        desk.Store.Writing = storing.Task;

        var choosing = session.ChooseAsync(Shop);
        Assert.Equal(Shop, session.Branch?.BranchId);

        if (failure is not null)
        {
            storing.SetException((Exception)Activator.CreateInstance(failure, "Depolama kapalı")!);
        }

        await choosing.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(Shop, session.Branch?.BranchId);
        Assert.Equal(Bins.Where(b => b.BranchId == Shop).Select(b => b.Id), session.Bins.Keys);

        var next = desk.Session();
        await next.LoadAsync();
        Assert.Equal(Shop, next.Branch?.BranchId);
    }

    /// <summary>A form may still name a shelf of the location before: the server refuses that one (<see cref="OtherLocationShelfTests"/>).</summary>
    [Theory]
    [InlineData(typeof(StockEntryPage), InventoryPermissions.StockEntryCreate, "Kaydet", "Raf")]
    [InlineData(typeof(StockEntryPage), InventoryPermissions.StockEntryAdjust, "Kaydet", "Raf")]
    [InlineData(typeof(StockExitPage), InventoryPermissions.StockExitSell, "Kaydet", "Kaynak raf")]
    [InlineData(typeof(StockExitPage), InventoryPermissions.StockExitWaste, "Kaydet", "Kaynak raf")]
    [InlineData(typeof(StockExitPage), InventoryPermissions.StockExitInternalUse, "Kaydet", "Kaynak raf")]
    [InlineData(typeof(StockExitPage), InventoryPermissions.ReservationsCreate, "Ayır", "Kaynak raf")]
    [InlineData(typeof(StockMovePage), InventoryPermissions.StockMoveMove, "Taşı", "Kaynak raf")]
    [InlineData(typeof(StockMovePage), InventoryPermissions.StockMoveCorrect, "Düzelt", "Kaynak raf")]
    [InlineData(typeof(ConditionChangePage), InventoryPermissions.StockConditionChange, "Durumu değiştir", "Raf")]
    [InlineData(typeof(DamagedPage), InventoryPermissions.DamagedMark, "Hasarlıya al", "Kaynak raf")]
    [InlineData(typeof(NewOrderPage), InventoryPermissions.ReservationsCreate, "Siparişi kaydet", null)]
    [InlineData(typeof(CounterFetchPage), InventoryPermissions.ReservationsCreate, "Depodan iste", null)]
    public async Task A_save_pressed_while_the_choice_is_still_kept_is_for_the_location_chosen(Type page, string permission, string save, string? box)
    {
        await using var desk = new Desk(permission);
        await desk.OpenAsync(page);
        await desk.Screen.RunAsync(() => desk.Screen.Parts<ProductPicker>()[0].ValueChanged.InvokeAsync(Product));
        await desk.Screen.TypeAsync("Miktar", "3");
        if (page == typeof(StockExitPage))
        {
            await desk.Screen.ClickAsync("Raf seç");
        }

        if (box is not null)
        {
            await desk.Screen.RunAsync(() => desk.Screen.Parts<BinPicker>().Single(p => p.Label == box).ResolveAsync("AA01"));
        }

        var (storing, shelves) = (new TaskCompletionSource(), new TaskCompletionSource());
        (desk.Store.Writing, desk.ShopShelves) = (storing.Task, shelves.Task);
        var choosing = desk.ChooseLocationAsync(Shop);
        await desk.Screen.ClickAsync(save);
        Assert.Equal("MGZ", Assert.Single(desk.Booked).At);

        storing.SetResult();
        shelves.SetResult();
        await choosing;
        Assert.Single(desk.Booked);
        Assert.Contains("Kaydedilmedi.", await desk.HtmlAsync(), StringComparison.Ordinal); // why it was not booked
    }

    /// <summary>A refusal is about the location it was sent for: it goes with that one, before the new shelves are there. "Siparişe çevir" is in <see cref="QuoteOrderScreenTests"/>.</summary>
    [Theory]
    [InlineData(typeof(StockEntryPage), InventoryPermissions.StockEntryCreate, "Kaydet")]
    [InlineData(typeof(StockExitPage), InventoryPermissions.StockExitInternalUse, "Kaydet")]
    [InlineData(typeof(CounterFetchPage), InventoryPermissions.ReservationsCreate, "Depodan iste")]
    public async Task A_refusal_goes_as_soon_as_another_location_is_chosen(Type page, string permission, string save)
    {
        await using var desk = new Desk(permission);
        await desk.OpenAsync(page);
        await desk.Screen.RunAsync(() => desk.Screen.Parts<ProductPicker>()[0].ValueChanged.InvokeAsync(Product));
        await desk.Screen.TypeAsync("Miktar", "3");
        await desk.Screen.ClickAsync(save);
        Assert.Contains("Kaydedilmedi.", await desk.HtmlAsync(), StringComparison.Ordinal);

        desk.ShopShelves = new TaskCompletionSource().Task;
        _ = desk.ChooseLocationAsync(Shop);
        Assert.DoesNotContain("Kaydedilmedi.", await desk.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>
    /// The form of a shelf is gone the moment another location is chosen, and what was pressed on it just then writes nothing. With the shelves of the
    /// new location there, the form works for that one.
    /// </summary>
    [Theory]
    [InlineData(Way.Box, false, "İç kullanım")]
    [InlineData(Way.Box, false, "Ayır")]
    [InlineData(Way.Label, false, "İç kullanım")]
    [InlineData(Way.Found, false, "İç kullanım")]
    [InlineData(Way.Box, true, "İç kullanım")]
    [InlineData(Way.Label, true, "İç kullanım")]
    [InlineData(Way.Found, true, "İç kullanım")]
    public async Task The_form_of_a_shelf_goes_as_soon_as_another_location_is_chosen(Way way, bool keptLate, string action)
    {
        await using var desk = new Desk(InventoryPermissions.StockExitInternalUse, InventoryPermissions.ReservationsCreate);
        await desk.OpenAsync(typeof(QuickOperationPage));
        await desk.ScanAsync("AA01");
        await desk.FillAsync(action);
        var save = desk.Screen.Button($"{action} · kaydet");

        var (storing, shelves) = (new TaskCompletionSource(), new TaskCompletionSource());
        (desk.Store.Writing, desk.ShopShelves) = (keptLate ? storing.Task : Task.CompletedTask, shelves.Task);
        var choosing = await desk.ChooseShopAsync(way);
        var stillDrawn = desk.Screen.Buttons($"{action} · kaydet").Any();
        await desk.Screen.RunAsync(() => save.OnClick.InvokeAsync(new())); // pressed while the screen was being drawn anew
        Assert.Empty(desk.Booked);
        Assert.Equal(Shop, desk.Location);
        Assert.False(stillDrawn);
        Assert.DoesNotContain("DEPO · AA01", await desk.HtmlAsync(), StringComparison.Ordinal);

        storing.SetResult();
        shelves.SetResult();
        await choosing;
        Assert.Equal((Shop, way == Way.Box ? string.Empty : "AA01"), (desk.Location, desk.Scanned));
        if (way == Way.Box)
        {
            await desk.ScanAsync("AA01");
        }

        Assert.Empty(desk.Screen.Parts<MudProgressLinear>());
        await desk.FillAsync(action);
        await desk.Screen.ClickAsync($"{action} · kaydet");
        Assert.Equal([("MGZ", "MGZ:AA01")], desk.Booked);
    }

    /// <summary>
    /// The rows of Hasarlı, with the form under one of them, go at the choice: its button would write the goods of the location before. Until the new
    /// shelves are there nothing calls the area empty.
    /// </summary>
    [Theory]
    [InlineData(InventoryPermissions.StockExitWaste, "Fire yaz")]
    [InlineData(InventoryPermissions.DamagedRestore, "Rafa geri al")]
    public async Task The_rows_of_Hasarli_go_as_soon_as_another_location_is_chosen(string permission, string action)
    {
        await using var desk = new Desk(permission);
        await desk.OpenAsync(typeof(DamagedPage));
        await desk.Screen.ClickAsync(action);
        var save = desk.Screen.Buttons(action)[^1];
        Assert.Equal(2, desk.Screen.Buttons(action).Count);

        var shelves = new TaskCompletionSource();
        desk.ShopShelves = shelves.Task;
        var choosing = desk.ChooseLocationAsync(Shop);
        Assert.Empty(desk.Screen.Buttons(action));
        await desk.Screen.RunAsync(() => save.OnClick.InvokeAsync(new())); // pressed while the screen was being drawn anew
        Assert.Empty(desk.Booked);
        Assert.DoesNotContain("alanı boş", await desk.HtmlAsync(), StringComparison.Ordinal);

        shelves.SetResult();
        await choosing;
        Assert.Single(desk.Screen.Buttons(action));
    }

    /// <summary>A shelf of the location before is still looked up when another location is chosen: its answer does not take the form back there.</summary>
    [Fact]
    public async Task A_shelf_still_looked_up_does_not_take_the_form_back()
    {
        await using var desk = new Desk(InventoryPermissions.StockExitInternalUse);
        await desk.OpenAsync(typeof(QuickOperationPage));
        await desk.ScanAsync("AA01");
        await desk.FillAsync("İç kullanım");
        var save = desk.Screen.Button("İç kullanım · kaydet");
        var (lookup, shelves) = (new TaskCompletionSource(), new TaskCompletionSource());
        (desk.Lookup, desk.ShopShelves) = (lookup.Task, shelves.Task);
        var scan = desk.ScanAsync("AA02");
        var choosing = desk.ChooseLocationAsync(Shop);
        lookup.SetResult();
        await scan;
        Assert.Equal(Shop, desk.Location);
        await desk.Screen.RunAsync(() => save.OnClick.InvokeAsync(new()));
        Assert.Empty(desk.Booked);

        shelves.SetResult();
        await choosing;
        Assert.Equal((Shop, string.Empty), (desk.Location, desk.Scanned));
        Assert.Empty(desk.Screen.Parts<MudProgressLinear>());
    }

    /// <summary>The rows of the shelf before come after the choice: nothing is looked up any more, and the progress bar does not come back.</summary>
    [Fact]
    public async Task The_rows_of_the_shelf_before_are_not_waited_for_any_more()
    {
        await using var desk = new Desk(InventoryPermissions.StockExitInternalUse);
        await desk.OpenAsync(typeof(QuickOperationPage));
        var rows = new TaskCompletionSource();
        desk.Rows = rows.Task;
        var scan = desk.ScanAsync("AA01");
        await desk.ChooseLocationAsync(Shop);
        rows.SetResult();
        await scan;
        Assert.Empty(desk.Screen.Parts<MudProgressLinear>());
    }

    /// <summary>
    /// The shop, the depot and the shop again in quick succession: its shelves come twice, and the second time a shelf was opened and its form filled
    /// in between. Both stay.
    /// </summary>
    [Fact]
    public async Task A_form_filled_between_two_answers_for_its_location_stays()
    {
        await using var desk = new Desk(InventoryPermissions.StockExitInternalUse);
        await desk.OpenAsync(typeof(QuickOperationPage));
        var (first, second) = (new TaskCompletionSource(), new TaskCompletionSource());
        desk.ShopShelves = first.Task;
        var one = desk.ChooseLocationAsync(Shop);
        await desk.ChooseLocationAsync(Depot);
        desk.ShopShelves = second.Task;
        var two = desk.ChooseLocationAsync(Shop);
        first.SetResult();
        await one;
        await desk.ScanAsync("AA01");
        await desk.FillAsync("İç kullanım");
        second.SetResult();
        await two;

        Assert.Equal((Shop, "AA01"), (desk.Location, desk.Scanned));
        await desk.Screen.ClickAsync("İç kullanım · kaydet");
        Assert.Equal([("MGZ", "MGZ:AA01")], desk.Booked);
    }

    /// <summary>The rows of the shelf before could not be read, and the answer comes after the choice: it is not said under the box of the new location.</summary>
    [Fact]
    public async Task What_was_wrong_with_the_shelf_before_is_not_said_at_the_new_location()
    {
        await using var desk = new Desk(InventoryPermissions.StockExitInternalUse);
        await desk.OpenAsync(typeof(QuickOperationPage));
        var (rows, shelves) = (new TaskCompletionSource(), new TaskCompletionSource());
        (desk.Rows, desk.RowsFail, desk.ShopShelves) = (rows.Task, true, shelves.Task);
        var scan = desk.ScanAsync("AA01");
        var choosing = desk.ChooseLocationAsync(Shop);
        rows.SetResult();
        await scan;
        shelves.SetResult();
        await choosing;

        Assert.DoesNotContain("Bağlantı yok.", await desk.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>The progress bar is that of the latest scan: an earlier one that ends meanwhile does not put it out.</summary>
    [Fact]
    public async Task The_bar_of_a_scan_stays_when_an_earlier_one_ends()
    {
        await using var desk = new Desk(InventoryPermissions.StockExitInternalUse);
        await desk.OpenAsync(typeof(QuickOperationPage));
        var (rows, lookup) = (new TaskCompletionSource(), new TaskCompletionSource());
        desk.Rows = rows.Task;
        var earlier = desk.ScanAsync("AA01"); // found; its rows are on their way
        desk.Lookup = lookup.Task;
        var later = desk.ScanAsync("AA02");
        rows.SetResult();
        await earlier;
        Assert.Single(desk.Screen.Parts<MudProgressLinear>());

        lookup.SetResult();
        await later;
        Assert.Empty(desk.Screen.Parts<MudProgressLinear>());
        Assert.Equal("AA02", desk.Scanned);
    }

    /// <summary>A label of another location: the bar says that its shelf is on the way while the shelves of that location are read.</summary>
    [Fact]
    public async Task The_bar_shows_while_the_shelves_of_a_scanned_location_are_read()
    {
        await using var desk = new Desk(InventoryPermissions.StockExitInternalUse);
        await desk.OpenAsync(typeof(QuickOperationPage));
        var shelves = new TaskCompletionSource();
        desk.ShopShelves = shelves.Task;
        var scan = await desk.ChooseShopAsync(Way.Label);
        Assert.Single(desk.Screen.Parts<MudProgressLinear>());

        shelves.SetResult();
        await scan;
        Assert.Empty(desk.Screen.Parts<MudProgressLinear>());
    }

    /// <summary>A scan moves the form to another location, and before its shelves are there a third one, or the first again, is chosen in the box: that choice stands.</summary>
    [Theory]
    [InlineData(Way.Label, false)]
    [InlineData(Way.Label, true)]
    [InlineData(Way.Found, false)]
    [InlineData(Way.Found, true)]
    public async Task A_scanned_shelf_gives_way_to_a_location_chosen_after_it(Way way, bool back)
    {
        await using var desk = new Desk(InventoryPermissions.StockExitInternalUse);
        await desk.OpenAsync(typeof(QuickOperationPage));
        var shelves = new TaskCompletionSource();
        desk.ShopShelves = shelves.Task;
        var scan = await desk.ChooseShopAsync(way);
        var last = back ? Depot : Kiosk;
        await desk.ChooseLocationAsync(last);
        shelves.SetResult();
        await scan;

        Assert.Equal((last, string.Empty), (desk.Location, desk.Scanned));
        Assert.Empty(desk.Screen.Parts<MudProgressLinear>());
        Assert.DoesNotContain("MGZ · AA01", await desk.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>Three locations, the depot being the device's. What is booked is kept and refused; whatever is given a task answers once it is done.</summary>
    private sealed class Desk : IAsyncDisposable
    {
        private HtmlRootComponent root;

        public Desk(params string[] permissions) => Screen = ComponentRenderer.CreateFor([InventoryPermissions.StockView, InventoryPermissions.BinsView, .. permissions], services =>
        {
            services.AddSingleton<NavigationManager>(new TransferScreenTests.Navigation());
            services.AddSupplyValueFromQueryProvider();
            services.AddSingleton<ILiveTransport>(new FakeLiveTransport());
            services.AddSingleton<IPreferenceStore>(Store);
            services.AddSingleton(Fake.Of<IInventoryClient>(InventoryAsync));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((name, args) => Task.FromResult<object>(name switch
            {
                nameof(IStockOperationsClient.GetFormAsync) => Of(Product),
                nameof(IStockOperationsClient.GetReasonsAsync) => Of<IReadOnlyList<StockReasonInfo>>([]),
                nameof(IStockOperationsClient.SuggestAsync) => Of<IReadOnlyList<PickSuggestionInfo>>([]),
                nameof(IStockOperationsClient.PostAsync) => Book<StockOperationResult>(((StockOperationRequest)args[1]!).BranchId, ((StockOperationRequest)args[1]!).Lines[0]),
                _ => throw new NotSupportedException(name),
            })));
            services.AddSingleton(Fake.Of<IOrdersClient>((name, args) => Task.FromResult<object>(name == nameof(IOrdersClient.CreateAsync)
                ? Book<OrderOperationResult>(((CreateOrderRequest)args[0]!).BranchId, ((CreateOrderRequest)args[0]!).Lines[0]) : throw new NotSupportedException(name))));
            services.AddSingleton(Fake.Of<IStockClient>(async (name, _) =>
            {
                await (name == nameof(IStockClient.GetBinContentsAsync) ? Rows : Task.CompletedTask);
                return name switch
                {
                    nameof(IStockClient.GetProductStockAsync) => Of(new ProductStockDetail(Product.ProductId, new ProductStockLevels(Product.ProductId, []), [])),
                    nameof(IStockClient.GetBinContentsAsync) when RowsFail => ApiResult<BinContents>.Failed(["Bağlantı yok."]),
                    nameof(IStockClient.GetBinContentsAsync) => Of(new BinContents(DepotShelf, 1,
                        [new BinContentRow(Product.ProductId, "RLM-1", "6205", Product.BaseUnitId, Guid.NewGuid(), new DateOnly(2026, 1, 1), Condition, 5, DocumentRef.None)])),
                    _ => throw new NotSupportedException(name),
                };
            }));
            services.AddSingleton(Fake.Of<ICatalogClient>((_, _) => Task.FromResult<object>(Of<IReadOnlyList<UnitSummary>>([]))));
            services.AddSingleton(Fake.Of<IPartiesClient>((_, _) => Task.FromResult<object>(ApiResult<PartyListItem>.Failed(["Bulunamadı."]))));
            services.AddSingleton(Fake.Of<ISearchClient>((name, _) => Task.FromResult<object>(name == nameof(ISearchClient.GetCurrentDeviceAsync)
                ? Of(new CurrentDeviceResponse(Guid.NewGuid(), "Tezgah", Channels.Computer, Depot)) : throw new NotSupportedException(name))));
        });

        public ComponentRenderer Screen { get; }

        /// <summary>What the browser keeps of the choices.</summary>
        public SlowStore Store { get; } = new();

        /// <summary>The shelves of the shop.</summary>
        public Task ShopShelves { get; set; } = Task.CompletedTask;

        /// <summary>The lookup of one shelf.</summary>
        public Task Lookup { get; set; } = Task.CompletedTask;

        /// <summary>The rows of a shelf.</summary>
        public Task Rows { get; set; } = Task.CompletedTask;

        /// <summary>The rows of a shelf cannot be read.</summary>
        public bool RowsFail { get; set; }

        /// <summary>The server has the shop under the depot's code by now.</summary>
        public bool CodesChanged { get; set; }

        /// <summary>Every request in its turn: the location it is for, and the shelf its first line names.</summary>
        public List<(string At, string? Shelf)> Booked { get; } = [];

        public Guid? Location => LocationBox.GetState(s => s.Value);

        /// <summary>The text of the shelf box of Hızlı İşlem.</summary>
        public string? Scanned => Box.GetState(b => b.Value);

        private MudSelect<Guid?> LocationBox => Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon");

        private MudTextField<string> Box => Screen.Parts<MudTextField<string>>().Single(b => b.Label == ShelfBox);

        public OperationSession Session() => new(Screen.Service<IInventoryClient>(), Screen.Service<IStockOperationsClient>(), Screen.Service<LocationPreference>());

        public async Task OpenAsync(Type page)
        {
            root = await (Task<HtmlRootComponent>)typeof(ComponentRenderer).GetMethod(nameof(ComponentRenderer.ShowAsync))!.MakeGenericMethod(page)
                .Invoke(Screen, [new Dictionary<string, object?>()])!;
            Assert.Equal(Depot, Location);
        }

        public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

        public Task ChooseLocationAsync(Guid location) => Screen.RunAsync(() => LocationBox.ValueChanged.InvokeAsync(location));

        public async Task ScanAsync(string text)
        {
            await Screen.TypeAsync(ShelfBox, text);
            await Screen.RunAsync(() => Box.OnAdornmentClick.InvokeAsync(new()));
        }

        /// <summary>The form goes to the shop in one of the three ways; done once the page knows it, with what is still on its way.</summary>
        public async Task<Task> ChooseShopAsync(Way way)
        {
            var asked = Store.Asked;
            var lookup = new TaskCompletionSource();
            (Lookup, CodesChanged) = (way == Way.Found ? lookup.Task : Task.CompletedTask, way == Way.Found);
            var choosing = way switch
            {
                Way.Box => ChooseLocationAsync(Shop),
                Way.Label => ScanAsync("B:MGZ:AA01"),
                _ => ScanAsync("AA01"),
            };
            lookup.SetResult();
            for (var i = 0; i < 500 && Store.Asked == asked; i++)
            {
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }

            Assert.Equal(asked + 1, Store.Asked);
            CodesChanged = false;
            return choosing;
        }

        /// <summary>The only row of the shelf, three pieces and what to do with them.</summary>
        public async Task FillAsync(string action)
        {
            await Screen.TapAsync("6205");
            await Screen.TypeAsync("Miktar", "3");
            await Screen.ClickAsync(action);
        }

        private async Task<object> InventoryAsync(string name, object?[] args)
        {
            switch (name)
            {
                case nameof(IInventoryClient.GetBinBranchesAsync):
                    return Of<IReadOnlyList<BinBranchSummary>>([new(Depot, "DEPO", "Depo", true, 2, 2), new(Shop, "MGZ", "Mağaza", true, 1, 1), new(Kiosk, "SUBE", "Şube", true, 0, 0)]);
                case nameof(IInventoryClient.GetStorageConditionsAsync):
                    return Of<IReadOnlyList<StorageConditionInfo>>([new(Condition, "Kutulu", 1, true, false, true)]);
                case nameof(IInventoryClient.GetBinsAsync):
                    await ((Guid)args[0]! == Shop ? ShopShelves : Task.CompletedTask);
                    return Of<IReadOnlyList<BinInfo>>([.. Bins.Where(b => b.BranchId == (Guid)args[0]!)]);
                case nameof(IInventoryClient.ResolveBinAsync):
                    var changed = CodesChanged;
                    await Lookup;
                    return changed ? Of(ShopShelf) : Of(Bins.Single(b => BinLabel.Format(b.BranchCode, b.Code) == (string)args[0]!));
                default:
                    throw new NotSupportedException(name);
            }
        }

        private ApiResult<T> Book<T>(Guid? branch, OperationLine line)
        {
            var shelf = Bins.SingleOrDefault(b => b.Id == (line.FromBinId ?? line.ToBinId));
            Booked.Add((branch == Depot ? "DEPO" : branch == Shop ? "MGZ" : "?", shelf is null ? null : $"{shelf.BranchCode}:{shelf.Code}"));
            return ApiResult<T>.Failed(["Kaydedilmedi."]);
        }

        private static ApiResult<T> Of<T>(T value) => ApiResult<T>.Success(value);

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
