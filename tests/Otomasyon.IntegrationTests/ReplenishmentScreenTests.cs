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
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Pages.Stock;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>The screens of T2-07 as they are used; the pages are drawn whole and their clients answer from here.</summary>
public sealed class ReplenishmentScreenTests
{
    private static readonly Guid Depot = Guid.NewGuid();
    private static readonly Guid Store = Guid.NewGuid();

    private static readonly MinMaxRow Few = new(
        Store, "MAĞAZA", Guid.NewGuid(), "RLM-000001", "6205 ZZ", "SKF", "Adet", true, 4, 1.5m, 3, 8.5m, 10, 20, 1.5m);

    [Fact]
    public async Task The_report_shows_both_kinds_with_their_counts_and_sends_its_filters()
    {
        await using var shop = new Shop
        {
            Levels = query => query.Kind == MinMaxKind.Below
                ? new(2, [Few], 2, 7)
                : new(1, [Few with { InternalCode = "RLM-000009", IsActive = false, OnHand = 26, Difference = 6, Min = null }], 2, 1),
        };
        await shop.ShowAsync<MinMaxPage>();
        var html = await shop.HtmlAsync();

        Assert.All(["Min Altı / Maks Üstü", "Min altı (2)", "Maks üstü (7)", "MAĞAZA", "RLM-000001", "6205 ZZ", "SKF", "8,5", ">1,5</b> Adet", "Daha fazla göster (1 / 2)"],
            text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.DoesNotContain("Pasif", html, StringComparison.Ordinal);
        Assert.Contains(shop.Screen.Parts<MudSelectItem<Guid?>>(), item => item.Value is null); // every location at once

        await shop.ChooseAsync("Lokasyon", Store);
        await shop.Screen.TypeAsync("İç kod ya da tam kod içinde", "62 05");
        await shop.Screen.RunAsync(() => shop.Screen.Parts<MudChipSet<MinMaxKind>>().Single().SelectedValueChanged.InvokeAsync(MinMaxKind.Above));
        html = await shop.HtmlAsync();

        Assert.All(["RLM-000009", "Pasif", "Min altı (2)", "Maks üstü (1)", "—"], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Equal(new MinMaxQuery(MinMaxKind.Above, Store, "62 05"), shop.LevelQueries[^1]);
        Assert.Equal($"kind=above&skip=0&take=50&branchId={Store}&q=62%2005", shop.LevelQueries[^1].ToQueryString());
        var export = shop.Screen.Parts<ExcelExportButton>().Single();
        Assert.Equal(("min-alti-maks-ustu", InventoryPermissions.StockExport, $"branchId={Store}&kind=above&q=62%2005"), (export.Key, export.Permission, export.Query!()));
    }

    /// <summary>What the goods, the orders and the transfers of the location do is followed; a level of a card everywhere.</summary>
    [Fact]
    public async Task The_report_follows_what_changes_its_rows()
    {
        await using var shop = new Shop { Levels = _ => new(1, [Few], 1, 0) };
        await shop.ShowAsync<MinMaxPage>();
        await shop.ChooseAsync("Lokasyon", Store);
        foreach (var signal in new LiveSignal[]
        {
            new(LiveTopic.Stock, [], [], [Store]), new(LiveTopic.Transfers, [], [], [Depot, Store]), new(LiveTopic.Reservations, [], [], [Store]), new(LiveTopic.Catalog, [Few.ProductId], [], []),
        })
        {
            var before = shop.LevelQueries.Count;
            shop.Live.Send(signal);
            await shop.UntilAsync(() => shop.LevelQueries.Count > before);
        }

        var read = shop.LevelQueries.Count;
        shop.Live.Send(new LiveSignal(LiveTopic.Stock, [], [], [Depot]));
        await Task.Delay(LiveRefresher.DefaultDelay * 3, TestContext.Current.CancellationToken);
        Assert.Equal(read, shop.LevelQueries.Count);
    }

    /// <summary>The two pages with their clients.</summary>
    private sealed class Shop : IAsyncDisposable
    {
        private HtmlRootComponent root;

        public Shop()
        {
            Screen = ComponentRenderer.CreateFor([InventoryPermissions.StockView, InventoryPermissions.StockExport, TransferPermissions.Create], services =>
            {
                services.AddSingleton<ILiveTransport>(Live);
                services.AddSupplyValueFromQueryProvider();
                services.AddSingleton(Fake.Of<IReplenishmentClient>((name, args) =>
                {
                    Assert.Equal(nameof(IReplenishmentClient.GetLevelsAsync), name);
                    LevelQueries.Add((MinMaxQuery)args[0]!);
                    return Task.FromResult<object>(ApiResult<MinMaxList>.Success(Levels(LevelQueries[^1])));
                }));
                services.AddSingleton(Fake.Of<IStockClient>((name, _) => Task.FromResult<object>(name == nameof(IStockClient.GetStockBranchesAsync)
                    ? ApiResult<IReadOnlyList<StockBranchSummary>>.Success([new(Depot, "DEPO", "Merkez Depo"), new(Store, "MAĞAZA", "Çarşı Mağaza")])
                    : throw new NotSupportedException(name))));
                services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<ISearchClient>((name, _) => Task.FromResult<object>(name == nameof(ISearchClient.GetCurrentDeviceAsync)
                    ? ApiResult<CurrentDeviceResponse>.Failed(["Cihaz yok."])
                    : throw new NotSupportedException(name))));
            });
        }

        public ComponentRenderer Screen { get; }

        public FakeLiveTransport Live { get; } = new();

        /// <summary>The report as the server answers it.</summary>
        public Func<MinMaxQuery, MinMaxList> Levels { get; init; } = _ => new(0, [], 0, 0);

        public List<MinMaxQuery> LevelQueries { get; } = [];

        public async Task ShowAsync<T>() where T : IComponent => root = await Screen.ShowAsync<T>([]);

        public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

        public Task ChooseAsync(string label, Guid? branchId) => Screen.RunAsync(() =>
            Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == label).ValueChanged.InvokeAsync(branchId));

        public async Task UntilAsync(Func<bool> seen)
        {
            for (var i = 0; i < 100 && !seen(); i++)
            {
                await Task.Delay(50);
            }

            Assert.True(seen(), "The screen did not follow.");
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
