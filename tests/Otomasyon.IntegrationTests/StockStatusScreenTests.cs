using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Pages.Stock;
using Otomasyon.Web.Ui.Reports;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>Stok Durumu as it is used; its clients answer from here.</summary>
public sealed class StockStatusScreenTests
{
    /// <summary>T2-07, C-2: it searches while the user types, as the other lists do, and the address it writes itself does not take the text back.</summary>
    [Fact]
    public async Task The_list_searches_while_the_user_types()
    {
        const string Box = "İç kod ya da tam kod içinde";
        var asked = new List<string?>();
        var navigation = new TransferScreenTests.Navigation();
        await using var screen = ComponentRenderer.CreateFor([InventoryPermissions.StockView], services =>
        {
            services.AddSingleton<NavigationManager>(navigation);
            services.AddSingleton<ILiveTransport>(new FakeLiveTransport());
            services.AddSupplyValueFromQueryProvider();
            services.AddSingleton(Fake.Of<IReportsClient>((name, args) =>
            {
                if (name == nameof(IReportsClient.GetBranchesAsync))
                {
                    return Task.FromResult<object>(ApiResult<IReadOnlyList<ReportBranchInfo>>.Success([]));
                }

                asked.Add(((StockReportQuery)args[0]!).Text);
                return Task.FromResult<object>(ApiResult<StockStatusList>.Failed(["Okunamadı."]));
            }));
            services.AddSingleton(Fake.Of<IInventoryClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<StorageConditionInfo>>.Success([]))));
            services.AddSingleton(Fake.Of<ICatalogClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["Cihaz yok."]))));
        });
        await screen.ShowAsync<StockStatusPage>([]);
        Assert.Equal([null], asked);

        foreach (var typed in new[] { "62", "62 05" })
        {
            await screen.KeyAsync(Box, typed);
            for (var i = 0; i < 40 && asked[^1] != typed; i++)
            {
                await Task.Delay(50, TestContext.Current.CancellationToken);
            }

            Assert.Equal(typed, asked[^1]);
        }

        Assert.Equal([null, "62", "62 05"], asked);
        Assert.Contains("62%2005", navigation.Uri, StringComparison.Ordinal);
    }
}
