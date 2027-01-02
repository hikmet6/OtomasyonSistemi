using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Movements;
using Otomasyon.Web.Ui.Pages.Stock;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Preferences;
using Otomasyon.Web.Ui.Reports;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The lists whose filters live in the address and that follow the live signals: the address and the list say the same,
/// whichever way the user came to the address and however quickly another one followed (SOLID-10 E-bug-1, E-bug-5).
/// </summary>
public sealed class FilterAddressScreenTests
{
    private static readonly Guid Shop = Guid.NewGuid();
    private static readonly Guid Depot = Guid.NewGuid();
    private static readonly Guid Card = Guid.NewGuid();
    private static readonly Guid Shelf = Guid.NewGuid();

    public static TheoryData<string> Pages => [nameof(MovementHistoryPage), nameof(StockStatusPage), nameof(BinContentsReportPage)];

    /// <summary>Filtered on the page, opened with other filters by a link, and the browser's Back: the list is that of the address again.</summary>
    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Back_to_an_address_the_page_wrote_reads_its_filters_again(string page)
    {
        await using var place = new Place(page);
        await place.OpenAsync();
        await place.Screen.RunAsync(() => place.Location.ValueChanged.InvokeAsync(Shop));
        var written = place.Navigation.Uri;
        Assert.Equal((Shop, 2), (place.Asked[^1].Branch, place.Asked.Count));

        await place.GoAsync($"{place.Path}?lokasyon={Depot}");
        Assert.Equal((Depot, 3), (place.Asked[^1].Branch, place.Asked.Count));

        await place.GoAsync(written);
        Assert.Equal((Shop, 4), (place.Asked[^1].Branch, place.Asked.Count));
        Assert.Equal(Shop, place.Location.GetState(x => x.Value));
    }

    /// <summary>An address overtaken while the name of its card or shelf is looked up leaves nothing of itself in the boxes or the list.</summary>
    [Theory]
    [MemberData(nameof(Pages))]
    public async Task An_address_overtaken_by_another_one_leaves_no_filter_behind(string page)
    {
        await using var place = new Place(page);
        await place.OpenAsync();
        var late = place.Hold();
        await place.GoAsync($"{place.Path}?lokasyon={Shop}&urun={Card}&raf={Shelf}");
        Assert.True(place.Waits);

        await place.GoAsync($"{place.Path}?lokasyon={Depot}");
        late.SetResult();
        await place.SettledAsync();

        Assert.Equal((Depot, null, null), place.Asked[^1]);
        Assert.Equal(2, place.Asked.Count);
        Assert.Equal(Depot, place.Location.GetState(x => x.Value));
        Assert.All(place.Screen.Parts<ProductPicker>(), box => Assert.Null(box.Value));
        Assert.All(place.Screen.Parts<BinPicker>(), box => Assert.Null(box.Value));
    }

    /// <summary>A filter chosen while the name of the address's card or shelf is looked up is kept, beside the address's own.</summary>
    [Theory]
    [MemberData(nameof(Pages))]
    public async Task A_filter_chosen_during_the_lookup_stays_and_the_name_still_comes(string page)
    {
        await using var place = new Place(page);
        await place.OpenAsync();
        var late = place.Hold();
        await place.GoAsync($"{place.Path}?lokasyon={Shop}&urun={Card}&raf={Shelf}");
        Assert.True(place.Waits);
        await place.ChooseAsync();
        late.SetResult();
        await place.SettledAsync();

        Assert.Equal(Shop, place.Asked[^1].Branch);
        Assert.True(place.Chosen);
        Assert.All(place.Screen.Parts<ProductPicker>(), box => Assert.Equal(Card, box.Value?.ProductId));
        Assert.All(place.Screen.Parts<BinPicker>(), box => Assert.Equal(Shelf, box.Value?.Id));
    }

    /// <summary>The browser never says whether it kept the choice: the address and the list are those of the chosen location all the same.</summary>
    [Theory]
    [MemberData(nameof(Pages))]
    public async Task A_chosen_location_is_read_before_the_browser_kept_the_choice(string page)
    {
        await using var place = new Place(page);
        await place.OpenAsync();
        place.Store.Writing = new TaskCompletionSource().Task;
        _ = place.Screen.RunAsync(() => place.Location.ValueChanged.InvokeAsync(Shop));
        await place.SettledAsync();

        Assert.Equal((Shop, 2), (place.Asked[^1].Branch, place.Asked.Count));
        Assert.Contains($"lokasyon={Shop}", place.Navigation.Uri, StringComparison.Ordinal);
    }

    /// <summary>One of the pages, with two locations, a card and a shelf; the names of the last two come when the test says.</summary>
    private sealed class Place : IAsyncDisposable
    {
        private readonly string page;
        private TaskCompletionSource? held;

        public Place(string page)
        {
            this.page = page;
            Navigation.NavigateTo($"{Path}?lokasyon={Depot}");
            Screen = ComponentRenderer.CreateFor(
                [InventoryPermissions.StockView, InventoryPermissions.MovementsView, InventoryPermissions.BinsView, CatalogPermissions.ProductsView], services =>
                {
                    services.AddSingleton<NavigationManager>(Navigation);
                    services.AddSingleton<IPreferenceStore>(Store);
                    services.AddSingleton(Fake.Of<IReportsClient>((name, args) => Task.FromResult(Report(name, args))));
                    services.AddSingleton(Fake.Of<IInventoryClient>(async (name, _) =>
                    {
                        if (name == nameof(IInventoryClient.GetStorageConditionsAsync))
                        {
                            return ApiResult<IReadOnlyList<StorageConditionInfo>>.Success([]);
                        }

                        await NamedAsync();
                        return ApiResult<IReadOnlyList<BinInfo>>.Success([new(Shelf, Shop, "MGZ", BinKind.Shelf, "AA01", null, true, true)]);
                    }));
                    services.AddSingleton(Fake.Of<IStockOperationsClient>(async (_, _) =>
                    {
                        await NamedAsync();
                        return ApiResult<ProductStockForm>.Success(new(Card, "RLM-1", "6205", true, Guid.NewGuid(), "Adet", false, [], false, false));
                    }));
                    services.AddSingleton(Fake.Of<ICatalogClient>((name, _) => Task.FromResult<object>(name == nameof(ICatalogClient.GetBrandsAsync)
                        ? ApiResult<IReadOnlyList<BrandSummary>>.Success([]) : ApiResult<IReadOnlyList<CategorySummary>>.Success([]))));
                    services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => throw new NotSupportedException(name)));
                    services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["Cihaz yok."]))));
                    services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
                    services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
                });
        }

        public ComponentRenderer Screen { get; }

        public TransferScreenTests.Navigation Navigation { get; } = new();

        /// <summary>What the browser keeps of the choices.</summary>
        public SlowStore Store { get; } = new();

        /// <summary>What the list was asked with, in turn.</summary>
        public List<(Guid? Branch, Guid? Card, Guid? Shelf)> Asked { get; } = [];

        public bool Waits { get; private set; }

        public string Path => page switch
        {
            nameof(MovementHistoryPage) => ReportTexts.MovementsPath,
            nameof(StockStatusPage) => ReportTexts.StockStatusPath,
            _ => ReportTexts.BinContentsPath,
        };

        public MudSelect<Guid?> Location => Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon");

        public Task OpenAsync() => page switch
        {
            nameof(MovementHistoryPage) => Screen.ShowAsync<MovementHistoryPage>([]),
            nameof(StockStatusPage) => Screen.ShowAsync<StockStatusPage>([]),
            _ => Screen.ShowAsync<BinContentsReportPage>([]),
        };

        /// <summary>Another filter of the page: the kind of a movement, what may be sold, the letter of a shelf.</summary>
        public Task ChooseAsync() => Screen.RunAsync(() => page switch
        {
            nameof(MovementHistoryPage) => Screen.Parts<MudSelect<MovementKind?>>().Single().ValueChanged.InvokeAsync(MovementKind.Receipt),
            nameof(StockStatusPage) => Screen.Parts<MudSwitch<bool>>().Single(s => s.Label == "Yalnız satılabilir").ValueChanged.InvokeAsync(true),
            _ => Screen.Parts<MudTextField<string>>().Single(b => b.Label == "Raf harfi").ValueChanged.InvokeAsync("A"),
        });

        /// <summary>The list was last asked with the filter of <see cref="ChooseAsync"/>.</summary>
        public bool Chosen { get; private set; }

        public async Task GoAsync(string address)
        {
            await Screen.RunAsync(() =>
            {
                Navigation.NavigateTo(address);
                return Task.CompletedTask;
            });
            await SettledAsync();
        }

        /// <summary>Everything that needs no held answer has run.</summary>
        public async Task SettledAsync()
        {
            for (var i = 0; i < 5; i++)
            {
                await Task.Delay(20, TestContext.Current.CancellationToken);
                await Screen.RunAsync(() => Task.CompletedTask);
            }
        }

        public TaskCompletionSource Hold() => held = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private async Task NamedAsync()
        {
            if (held is { } answer)
            {
                Waits = true;
                await answer.Task;
            }
        }

        private object Report(string name, object?[] args)
        {
            switch (name)
            {
                case nameof(IReportsClient.GetBranchesAsync):
                    return ApiResult<IReadOnlyList<ReportBranchInfo>>.Success([new(Shop, "MGZ", "Mağaza", true), new(Depot, "DEPO", "Depo", true)]);
                case nameof(IReportsClient.GetMovementUsersAsync):
                    return ApiResult<IReadOnlyList<MovementUserInfo>>.Success([]);
                case nameof(IReportsClient.GetMovementsAsync):
                    var movements = (MovementQuery)args[0]!;
                    Asked.Add((movements.BranchId, movements.ProductId, movements.BinId));
                    Chosen = movements.Kind == MovementKind.Receipt;
                    return ApiResult<MovementList>.Success(new([], 0, false));
                case nameof(IReportsClient.GetStockStatusAsync):
                    var stock = (StockReportQuery)args[0]!;
                    Asked.Add((stock.BranchId, stock.ProductId, stock.BinId));
                    Chosen = stock.OnlyAvailable;
                    return ApiResult<StockStatusList>.Success(new([], 0));
                case nameof(IReportsClient.GetBinContentsAsync):
                    var contents = (StockReportQuery)args[0]!;
                    Asked.Add((contents.BranchId, contents.ProductId, contents.BinId));
                    Chosen = contents.Prefix == "A";
                    return ApiResult<BinContentsReportList>.Success(new([], 0));
                default:
                    throw new NotSupportedException(name);
            }
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
