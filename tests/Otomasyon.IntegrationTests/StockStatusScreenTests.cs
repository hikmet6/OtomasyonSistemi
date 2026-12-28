using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.SharedKernel.Live;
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
    private const string Box = "İç kod ya da tam kod içinde";

    /// <summary>T2-07, C-2: it searches while the user types, as the other lists do, and the address it writes itself does not take the text back.</summary>
    [Fact]
    public async Task The_list_searches_while_the_user_types()
    {
        var asked = new List<string?>();
        var navigation = new TransferScreenTests.Navigation();
        await using var screen = Screen(asked, navigation);
        await screen.ShowAsync<StockStatusPage>([]);
        Assert.Equal([null], asked);

        foreach (var typed in new[] { "62", "62 05" })
        {
            await screen.KeyAsync(Box, typed);
            await UntilAsync(() => asked[^1] == typed);
        }

        Assert.Equal([null, "62", "62 05"], asked);
        Assert.Contains("62%2005", navigation.Uri, StringComparison.Ordinal);
    }

    /// <summary>T2-07, P-9: one character asks nothing; the address, the Excel file, a live read and the other filters keep the search the list shows.</summary>
    [Fact]
    public async Task One_character_leaves_the_list_as_it_is()
    {
        var asked = new List<string?>();
        var navigation = new TransferScreenTests.Navigation();
        var live = new FakeLiveTransport();
        await using var screen = Screen(asked, navigation, live);
        await screen.ShowAsync<StockStatusPage>([]);
        await screen.KeyAsync(Box, "62");
        await UntilAsync(() => asked.Count == 2);
        await screen.KeyAsync(Box, "6");
        await Task.Delay(600, TestContext.Current.CancellationToken);
        Assert.Equal([null, "62"], asked);
        string Exported() => screen.Parts<ExcelExportButton>().Single().Query!() ?? "";
        Assert.All([navigation.Uri, Exported()], said => Assert.Matches("(ara|q)=62(&|$)", said));

        live.Send(new LiveSignal(LiveTopic.Stock, [], [], []));
        await UntilAsync(() => asked.Count == 3);
        await screen.RunAsync(() => screen.Parts<MudSwitch<bool>>().Single().ValueChanged.InvokeAsync(true));
        Assert.Equal([null, "62", "62", "62"], asked);
        Assert.All([navigation.Uri, Exported()], said => Assert.Matches("(ara|q)=62(&|$)", said));

        await screen.KeyAsync(Box, "");
        await UntilAsync(() => asked.Count == 5);
        Assert.Null(asked[^1]);
        Assert.All([navigation.Uri, Exported()], said => Assert.DoesNotContain("62", said, StringComparison.Ordinal));
    }

    /// <summary>T2-07, P-9: an address with one character, kept from before, opens the whole list.</summary>
    [Fact]
    public async Task An_address_with_one_character_opens_the_whole_list()
    {
        var asked = new List<string?>();
        var navigation = new TransferScreenTests.Navigation();
        navigation.NavigateTo("/stok-durumu?ara=6");
        await using var screen = Screen(asked, navigation);
        await screen.ShowAsync<StockStatusPage>([]);
        Assert.Equal([null], asked);

        navigation.NavigateTo("/stok-durumu?ara=62");
        await UntilAsync(() => asked.Count == 2);
        Assert.Equal("62", asked[^1]);
    }

    private static async Task UntilAsync(Func<bool> seen)
    {
        for (var i = 0; i < 60 && !seen(); i++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.True(seen(), "The list was not asked.");
    }

    private static ComponentRenderer Screen(List<string?> asked, TransferScreenTests.Navigation navigation, FakeLiveTransport? live = null) =>
        ComponentRenderer.CreateFor([InventoryPermissions.StockView], services =>
        {
            services.AddSingleton<NavigationManager>(navigation);
            services.AddSingleton<ILiveTransport>(live ?? new FakeLiveTransport());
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
}
