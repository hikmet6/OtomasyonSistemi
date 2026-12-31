using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Operations;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>Hasarlı / Bozuk drawn whole (T2-09): "Hasarlıya al" and the form under a row are two forms, each stopped by its own boxes alone.</summary>
public sealed class DamagedScreenTests
{
    private static readonly Guid Depot = Guid.NewGuid();
    private static readonly Guid Bearing = Guid.NewGuid();
    private static readonly Guid Piece = Guid.NewGuid();
    private static readonly BinInfo Shelf = new(Guid.NewGuid(), Depot, "DEPO", BinKind.Shelf, "AB01", null, true, true);
    private static readonly BinInfo Area = new(Guid.NewGuid(), Depot, "DEPO", BinKind.Damaged, BinAreas.DamagedCode, null, true, true);
    private static readonly Guid Shop = Guid.NewGuid();
    private static readonly BinInfo ShopArea = new(Guid.NewGuid(), Shop, "MGZ", BinKind.Damaged, BinAreas.DamagedCode, null, true, true);
    private static readonly ProductStockForm Form = new(Bearing, "RLM-1", "6205 ZZ", true, Piece, "Adet", false, [], false, false);
    private const string Mark = "Hasarlıya al";
    private const string Restore = "Rafa geri al";

    [Fact]
    public async Task A_shelf_nobody_knows_stops_only_the_form_it_is_in()
    {
        await using var place = new Place();
        await place.OpenAsync();
        await place.Screen.TypeAsync("Kaynak raf", "ZZ99");
        await place.Screen.ClickAsync(Restore); // the row's button opens the form
        await place.Screen.TypeAsync("Hedef raf", "AB01");
        await place.Screen.ClickAsync(Mark);
        Assert.Empty(place.Sent);

        await place.Screen.ClickAsync(Restore, first: false);
        Assert.Equal((StockOperationKind.Restore, Shelf.Id), (Assert.Single(place.Sent).Kind, place.Sent[0].Line.ToBinId));
    }

    [Fact]
    public async Task A_shelf_nobody_knows_under_a_row_does_not_stop_the_form_above()
    {
        await using var place = new Place();
        await place.OpenAsync();
        await place.Screen.TypeAsync("Kaynak raf", "AB01");
        await place.Screen.ClickAsync(Restore);
        await place.Screen.TypeAsync("Hedef raf", "ZZ99");
        await place.Screen.ClickAsync(Restore, first: false);
        Assert.Empty(place.Sent);

        await place.Screen.ClickAsync(Mark);
        Assert.Equal((StockOperationKind.Damage, Shelf.Id), (Assert.Single(place.Sent).Kind, place.Sent[0].Line.FromBinId));
    }

    /// <summary>The shelf typed in a form that was opened anew belongs to the form before it.</summary>
    [Fact]
    public async Task A_form_opened_again_starts_with_an_empty_shelf()
    {
        await using var place = new Place();
        await place.OpenAsync();
        await place.Screen.ClickAsync(Restore);
        await place.Screen.TypeAsync("Hedef raf", "ZZ99");
        Assert.True(place.Screen.Service<UnreadNumbers>().Any(null));

        await place.Screen.ClickAsync(Restore);
        Assert.False(place.Screen.Service<UnreadNumbers>().Any(null));
        await place.Screen.TypeAsync("Hedef raf", "ZZ99");
        await place.Screen.ClickAsync(Restore, first: false);
        Assert.Empty(place.Sent);
    }

    /// <summary>Pressed twice while the shelf is looked up, the page writes once, and with that shelf; "Vazgeç" meanwhile, and it writes nothing.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_press_during_the_lookup_writes_once_with_the_shelf(bool givesUp)
    {
        await using var place = new Place();
        await place.OpenAsync();
        await place.Screen.ClickAsync(Restore);
        var answer = new TaskCompletionSource();
        place.Lookup = answer.Task;
        var typing = place.Screen.RunAsync(() => place.Screen.Parts<BinPicker>()[^1].ResolveAsync("AB01"));
        var (press, again) = (place.Screen.ClickAsync(Restore, first: false), place.Screen.ClickAsync(Restore, first: false));
        Assert.Empty(place.Sent);
        if (givesUp)
        {
            await place.Screen.ClickAsync("Vazgeç");
        }

        answer.SetResult();
        await Task.WhenAll(typing, press, again).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(givesUp ? [] : [Shelf.Id], place.Sent.Select(s => s.Line.ToBinId!.Value));
    }

    /// <summary>Hasarlı with more rows than one page of the API: the last ones are there to be put back too.</summary>
    [Fact]
    public async Task Every_row_of_the_damaged_area_is_shown()
    {
        await using var place = new Place { Rows = 501 };
        await place.OpenAsync();

        Assert.Equal(501, place.Screen.Buttons(Restore).Count);
    }

    /// <summary>Another location chosen while Hasarlı of the first is still read, or its shelves: the answer that comes later about the first is dropped.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_slower_answer_of_the_location_before_is_dropped(bool shelves)
    {
        await using var place = new Place { HasShop = true };
        var page = await place.Screen.ShowAsync<DamagedPage>([]);
        var slow = new TaskCompletionSource();
        (place.Late, place.LateShelves) = shelves ? (Task.CompletedTask, slow.Task) : (slow.Task, Task.CompletedTask);
        var first = place.ChooseAsync(Depot);
        await place.ChooseAsync(Shop);
        Assert.Equal((false, true), Shown(await place.Screen.HtmlAsync(page)));

        slow.SetResult();
        await first;
        Assert.Equal((false, true), Shown(await place.Screen.HtmlAsync(page)));
    }

    private static (bool Depot, bool Shop) Shown(string html) => (html.Contains("6205 ZZ", StringComparison.Ordinal), html.Contains("6004 ZZ", StringComparison.Ordinal));

    /// <summary>A reading that failed is not an empty area.</summary>
    [Fact]
    public async Task An_area_that_was_not_read_is_not_called_empty()
    {
        await using var place = new Place { HasShop = true, AreaFails = true };
        var page = await place.Screen.ShowAsync<DamagedPage>([]);
        await place.ChooseAsync(Shop);

        var html = await place.Screen.HtmlAsync(page);
        Assert.Contains("Hasarlı alanı okunamadı: Bağlantı yok.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Hasarlı alanı boş", html, StringComparison.Ordinal);
    }

    /// <summary>The form under a row knows neither unit nor condition of a card that was not read: it says why.</summary>
    [Fact]
    public async Task The_form_under_a_row_says_that_its_card_could_not_be_read()
    {
        await using var place = new Place { CardFails = true };
        var page = await place.Screen.ShowAsync<DamagedPage>([]);
        await place.ChooseAsync(Depot);
        Assert.DoesNotContain("Kart okunamadı.", await place.Screen.HtmlAsync(page), StringComparison.Ordinal);

        await place.Screen.ClickAsync(Restore);

        Assert.Contains("Kart okunamadı.", await place.Screen.HtmlAsync(page), StringComparison.Ordinal);
    }

    private sealed class Place : IAsyncDisposable
    {
        public Place() => Screen = ComponentRenderer.CreateFor([InventoryPermissions.DamagedMark, InventoryPermissions.DamagedRestore], services =>
        {
            services.AddSingleton(Fake.Of<IInventoryClient>(async (name, args) =>
            {
                switch (name)
                {
                    case nameof(IInventoryClient.GetBinBranchesAsync):
                        return Of<IReadOnlyList<BinBranchSummary>>([new(Depot, "DEPO", "Depo", true, 1, 1), .. HasShop ? [new BinBranchSummary(Shop, "MGZ", "Mağaza", true, 1, 1)] : Array.Empty<BinBranchSummary>()]);
                    case nameof(IInventoryClient.GetStorageConditionsAsync):
                        return Of<IReadOnlyList<StorageConditionInfo>>([]);
                    case nameof(IInventoryClient.GetBinsAsync):
                        if ((Guid)args[0]! == Shop)
                        {
                            return Of<IReadOnlyList<BinInfo>>([ShopArea]);
                        }

                        await LateShelves;
                        return Of<IReadOnlyList<BinInfo>>([Area, Shelf]);
                    case nameof(IInventoryClient.ResolveBinAsync):
                        await Lookup;
                        return (string)args[0]! == "B:DEPO:AB01" ? Of(Shelf) : ApiResult<BinInfo>.Failed(["Raf bulunamadı."]);
                    default:
                        throw new NotSupportedException(name);
                }
            }));
            services.AddSingleton(Fake.Of<IStockClient>(async (name, args) =>
            {
                Assert.Equal(nameof(IStockClient.GetBinContentsAsync), name);
                var shop = (Guid)args[0]! == ShopArea.Id;
                await (shop ? Task.CompletedTask : Late);
                return AreaFails ? ApiResult<BinContents>.Failed(["Bağlantı yok."]) : Of(new BinContents(Area, Rows, [.. Enumerable.Range(0, Rows).Skip((int)args[1]!).Take((int)args[2]!).Select(_ =>
                    new BinContentRow(Bearing, "RLM-1", shop ? "6004 ZZ" : "6205 ZZ", Piece, Guid.NewGuid(), new DateOnly(2026, 12, 1), Guid.NewGuid(), 3, default))]));
            }));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((name, args) =>
            {
                switch (name)
                {
                    case nameof(IStockOperationsClient.GetFormAsync):
                        return Task.FromResult<object>(CardFails ? ApiResult<ProductStockForm>.Failed(["Kart okunamadı."]) : Of(Form));
                    case nameof(IStockOperationsClient.GetReasonsAsync):
                        return Task.FromResult<object>(Of<IReadOnlyList<StockReasonInfo>>([]));
                    case nameof(IStockOperationsClient.PostAsync):
                        Sent.Add(((StockOperationKind)args[0]!, ((StockOperationRequest)args[1]!).Lines.Single()));
                        return Task.FromResult<object>(ApiResult<StockOperationResult>.Failed(["Kaydedilemedi."]));
                    default:
                        throw new NotSupportedException(name);
                }
            }));
            services.AddSingleton(Fake.Of<ISearchClient>((name, _) => Task.FromResult<object>(name == nameof(ISearchClient.GetCurrentDeviceAsync)
                ? ApiResult<CurrentDeviceResponse>.Failed(["Cihaz yok."]) : throw new NotSupportedException(name))));
        });

        public ComponentRenderer Screen { get; }

        /// <summary>How many rows Hasarlı holds.</summary>
        public int Rows { get; init; } = 1;

        /// <summary>A second location, so none is chosen when the page opens.</summary>
        public bool HasShop { get; init; }

        public bool AreaFails { get; init; }

        public bool CardFails { get; init; }

        /// <summary>Hasarlı of the depot is answered once this is done.</summary>
        public Task Late { get; set; } = Task.CompletedTask;

        /// <summary>The bins of the depot are answered once this is done.</summary>
        public Task LateShelves { get; set; } = Task.CompletedTask;

        /// <summary>A shelf is answered once this is done.</summary>
        public Task Lookup { get; set; } = Task.CompletedTask;

        public List<(StockOperationKind Kind, OperationLine Line)> Sent { get; } = [];

        private static ApiResult<T> Of<T>(T value) => ApiResult<T>.Success(value);

        public async Task OpenAsync()
        {
            await Screen.ShowAsync<DamagedPage>([]);
            await Screen.RunAsync(() => Screen.Parts<ProductPicker>().Single().ValueChanged.InvokeAsync(Form));
            await Screen.TypeAsync("Miktar", "1");
        }

        public Task ChooseAsync(Guid branch) =>
            Screen.RunAsync(() => Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").ValueChanged.InvokeAsync(branch));

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
