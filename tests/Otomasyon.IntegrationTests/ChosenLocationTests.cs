using Microsoft.AspNetCore.Components;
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
    private static readonly Guid Depot = Guid.NewGuid();
    private static readonly Guid Shop = Guid.NewGuid();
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
    }

    /// <summary>Two locations, the depot being the device's. What is booked is kept and refused; whatever is given a task answers once it is done.</summary>
    private sealed class Desk : IAsyncDisposable
    {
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
            services.AddSingleton(Fake.Of<IStockClient>((name, _) => Task.FromResult<object>(name switch
            {
                nameof(IStockClient.GetProductStockAsync) => Of(new ProductStockDetail(Product.ProductId, new ProductStockLevels(Product.ProductId, []), [])),
                nameof(IStockClient.GetBinContentsAsync) => Of(new BinContents(DepotShelf, 1,
                    [new BinContentRow(Product.ProductId, "RLM-1", "6205", Product.BaseUnitId, Guid.NewGuid(), new DateOnly(2026, 1, 1), Condition, 5, DocumentRef.None)])),
                _ => throw new NotSupportedException(name),
            })));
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

        /// <summary>Every request in its turn: the location it is for, and the shelf its first line names.</summary>
        public List<(string At, string? Shelf)> Booked { get; } = [];

        public Guid? Location => LocationBox.GetState(s => s.Value);

        private MudSelect<Guid?> LocationBox => Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon");

        public OperationSession Session() => new(Screen.Service<IInventoryClient>(), Screen.Service<IStockOperationsClient>(), Screen.Service<LocationPreference>());

        public async Task OpenAsync(Type page)
        {
            await (Task)typeof(ComponentRenderer).GetMethod(nameof(ComponentRenderer.ShowAsync))!.MakeGenericMethod(page)
                .Invoke(Screen, [new Dictionary<string, object?>()])!;
            Assert.Equal(Depot, Location);
        }

        public Task ChooseLocationAsync(Guid location) => Screen.RunAsync(() => LocationBox.ValueChanged.InvokeAsync(location));

        private async Task<object> InventoryAsync(string name, object?[] args)
        {
            switch (name)
            {
                case nameof(IInventoryClient.GetBinBranchesAsync):
                    return Of<IReadOnlyList<BinBranchSummary>>([new(Depot, "DEPO", "Depo", true, 2, 2), new(Shop, "MGZ", "Mağaza", true, 1, 1)]);
                case nameof(IInventoryClient.GetStorageConditionsAsync):
                    return Of<IReadOnlyList<StorageConditionInfo>>([new(Condition, "Kutulu", 1, true, false, true)]);
                case nameof(IInventoryClient.GetBinsAsync):
                    await ((Guid)args[0]! == Shop ? ShopShelves : Task.CompletedTask);
                    return Of<IReadOnlyList<BinInfo>>([.. Bins.Where(b => b.BranchId == (Guid)args[0]!)]);
                case nameof(IInventoryClient.ResolveBinAsync):
                    return Of(Bins.Single(b => BinLabel.Format(b.BranchCode, b.Code) == (string)args[0]!));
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
