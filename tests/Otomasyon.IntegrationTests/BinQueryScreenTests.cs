using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Stock;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>Raf Sorgula reads what is typed as every other shelf box does, but opens a shelf of any location by its label (SOLID-10 E-bug-6).</summary>
public sealed class BinQueryScreenTests
{
    [Theory]
    [InlineData("Hasarlı", "B:DEPO:HASARLI")]
    [InlineData("gelenler", "B:DEPO:GELENLER")]
    [InlineData(" ab01 ", "B:DEPO:AB01")]
    [InlineData("b:mgz:aa02", "B:MGZ:AA02")]
    [InlineData("B:MGZ:Hasarlı", "B:MGZ:HASARLI")]
    public async Task What_is_typed_opens_its_shelf(string typed, string label)
    {
        var (asked, html) = await QueryAsync(typed, locations: 1);
        Assert.Equal(label, asked);
        Assert.DoesNotContain("mud-alert", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("B:DEPO", 1, BinInput.UnreadableLabel)]
    [InlineData("AB01", 2, BinInput.NoLocation)]
    [InlineData("  ", 1, null)]
    public async Task What_names_no_shelf_says_why(string typed, int locations, string? said)
    {
        var (asked, html) = await QueryAsync(typed, locations);
        Assert.Null(asked);
        Assert.Equal(said is not null, html.Contains("mud-alert", StringComparison.Ordinal));
        Assert.Contains(said ?? "Raf Sorgula", html, StringComparison.Ordinal);
    }

    /// <summary>Types into the box and searches: the label the page went to, and the page.</summary>
    private static async Task<(string? Label, string Html)> QueryAsync(string typed, int locations)
    {
        var navigation = new TransferScreenTests.Navigation();
        BinBranchSummary[] branches = [new(Guid.NewGuid(), "DEPO", "Depo", true, 2, 2), new(Guid.NewGuid(), "MGZ", "Mağaza", true, 2, 2)];
        await using var screen = ComponentRenderer.CreateFor([InventoryPermissions.BinsView, InventoryPermissions.StockView], services =>
        {
            services.AddSingleton<NavigationManager>(navigation);
            services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => Task.FromResult<object>(name switch
            {
                nameof(IInventoryClient.GetBinBranchesAsync) => ApiResult<IReadOnlyList<BinBranchSummary>>.Success(branches[..locations]),
                nameof(IInventoryClient.GetStorageConditionsAsync) => ApiResult<IReadOnlyList<StorageConditionInfo>>.Success([]),
                _ => throw new NotSupportedException(name),
            })));
            services.AddSingleton(Fake.Of<ICatalogClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<UnitSummary>>.Success([]))));
            services.AddSingleton(Fake.Of<IStockClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["Aygıt yok."]))));
        });
        var root = await screen.ShowAsync<BinQueryPage>([]);
        await screen.TypeAsync("Raf kodu ya da etiket", typed);
        await screen.RunAsync(() => screen.Parts<MudTextField<string>>().Single().OnAdornmentClick.InvokeAsync(new MouseEventArgs()));

        var address = new Uri(navigation.Uri).Query;
        return (address.Length == 0 ? null : Uri.UnescapeDataString(address[(address.IndexOf('=', StringComparison.Ordinal) + 1)..]), await screen.HtmlAsync(root));
    }
}
