using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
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

    /// <summary>
    /// The menu opens the page without a label: it starts again, so that the address always names the shelf that is shown (SOLID-11 web-d).
    /// The same shelf asked for again gets its address, and the way back shows it.
    /// </summary>
    [Fact]
    public async Task Opened_again_from_the_menu_it_starts_empty()
    {
        var navigation = new TransferScreenTests.Navigation();
        navigation.NavigateTo("/raf-sorgula?etiket=B:DEPO:AB01");
        await using var screen = Screen(navigation, () => Task.CompletedTask);
        var root = await screen.ShowAsync<BinQueryPage>([]);
        Assert.Equal((true, "B:DEPO:AB01"), await ShownAsync());

        await GoAsync("/raf-sorgula");
        Assert.Equal((false, string.Empty), await ShownAsync());

        await screen.TypeAsync("Raf kodu ya da etiket", "ab01");
        await SearchAsync(screen);
        Assert.Equal((true, "B:DEPO:AB01"), await ShownAsync());
        Assert.Equal("/raf-sorgula?etiket=B%3ADEPO%3AAB01", new Uri(navigation.Uri).PathAndQuery);

        await GoAsync("/raf-sorgula");
        await GoAsync("/raf-sorgula?etiket=B:DEPO:AB01");
        Assert.Equal((true, "B:DEPO:AB01"), await ShownAsync());

        Task GoAsync(string address) => screen.RunAsync(() =>
        {
            navigation.NavigateTo(address);
            return Task.CompletedTask;
        });

        async Task<(bool Shelf, string? Typed)> ShownAsync() =>
            ((await screen.HtmlAsync(root)).Contains("Depo (DEPO) · AB01", StringComparison.Ordinal), Box(screen).GetState(b => b.Value));
    }

    /// <summary>A shelf still being read when the menu is pressed does not come up afterwards.</summary>
    [Fact]
    public async Task A_shelf_still_being_read_is_given_up_with_its_address()
    {
        var navigation = new TransferScreenTests.Navigation();
        navigation.NavigateTo("/raf-sorgula?etiket=B:DEPO:AB01");
        var answers = new TaskCompletionSource();
        await using var screen = Screen(navigation, () => answers.Task);
        var root = await screen.BeginAsync<BinQueryPage>();
        Assert.Contains("mud-progress-linear", await screen.HtmlAsync(root), StringComparison.Ordinal);

        await screen.RunAsync(() =>
        {
            navigation.NavigateTo("/raf-sorgula");
            return Task.CompletedTask;
        });
        Assert.DoesNotContain("mud-progress-linear", await screen.HtmlAsync(root), StringComparison.Ordinal);

        answers.SetResult();
        await root.QuiescenceTask;
        Assert.DoesNotContain("AB01", await screen.HtmlAsync(root), StringComparison.Ordinal);
    }

    /// <summary>The locations read again, or a location chosen while the device's is asked for: a bare code typed next is looked up at the shelf's, or the chosen one.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_location_box_stays_with_the_shelf_or_the_choice(bool again)
    {
        BinBranchSummary[] branches = [new(Guid.NewGuid(), "DEPO", "Depo", true, 2, 2), new(Guid.NewGuid(), "MGZ", "Mağaza", true, 2, 2)];
        var shelf = new BinInfo(Guid.NewGuid(), branches[1].BranchId, "MGZ", BinKind.Shelf, "AB01", null, true, true);
        var (fails, device) = (again, new TaskCompletionSource());
        var navigation = new TransferScreenTests.Navigation();
        navigation.NavigateTo(again ? "/raf-sorgula?etiket=B:MGZ:AB01" : "/raf-sorgula");
        await using var screen = ComponentRenderer.CreateFor([InventoryPermissions.BinsView, InventoryPermissions.StockView], services =>
        {
            services.AddSingleton<NavigationManager>(navigation);
            services.AddSupplyValueFromQueryProvider();
            services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => Task.FromResult<object>(name switch
            {
                nameof(IInventoryClient.GetBinBranchesAsync) => fails ? ApiResult<IReadOnlyList<BinBranchSummary>>.Failed(["Bağlantı yok."]) : ApiResult<IReadOnlyList<BinBranchSummary>>.Success(branches),
                nameof(IInventoryClient.GetStorageConditionsAsync) => ApiResult<IReadOnlyList<StorageConditionInfo>>.Success([]),
                nameof(IInventoryClient.ResolveBinAsync) => ApiResult<BinInfo>.Success(shelf),
                _ => throw new NotSupportedException(name),
            })));
            services.AddSingleton(Fake.Of<ICatalogClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<UnitSummary>>.Success([]))));
            services.AddSingleton(Fake.Of<IStockClient>((_, _) => Task.FromResult<object>(ApiResult<BinContents>.Success(new BinContents(shelf, 0, [])))));
            services.AddSingleton(Fake.Of<ISearchClient>(async (_, _) =>
            {
                await device.Task;
                return ApiResult<CurrentDeviceResponse>.Success(new CurrentDeviceResponse(Guid.NewGuid(), "Tezgah", Channels.Computer, branches[0].BranchId));
            }));
        });

        if (again)
        {
            device.SetResult();
            await screen.ShowAsync<BinQueryPage>([]);
            fails = false;
            await screen.ClickAsync("Yeniden dene");
        }
        else
        {
            var root = await screen.BeginAsync<BinQueryPage>();
            await screen.RunAsync(() => screen.Parts<MudSelect<Guid?>>().Single().ValueChanged.InvokeAsync(branches[1].BranchId));
            device.SetResult();
            await root.QuiescenceTask;
        }

        Assert.Equal(branches[1].BranchId, screen.Parts<MudSelect<Guid?>>().Single().GetState(s => s.Value));
    }

    private static MudTextField<string> Box(ComponentRenderer screen) => screen.Parts<MudTextField<string>>().Single();

    private static Task SearchAsync(ComponentRenderer screen) => screen.RunAsync(() => Box(screen).OnAdornmentClick.InvokeAsync(new MouseEventArgs()));

    /// <summary>The page over an address that names its shelf; every shelf is AB01 of the one location, read once <paramref name="answers"/> is done.</summary>
    private static ComponentRenderer Screen(NavigationManager navigation, Func<Task> answers)
    {
        var depot = new BinBranchSummary(Guid.NewGuid(), "DEPO", "Depo", true, 2, 2);
        var shelf = new BinInfo(Guid.NewGuid(), depot.BranchId, "DEPO", BinKind.Shelf, "AB01", null, true, true);
        return ComponentRenderer.CreateFor([InventoryPermissions.BinsView, InventoryPermissions.StockView], services =>
        {
            services.AddSingleton(navigation);
            services.AddSupplyValueFromQueryProvider();
            services.AddSingleton(Fake.Of<IInventoryClient>(async (name, _) =>
            {
                switch (name)
                {
                    case nameof(IInventoryClient.GetBinBranchesAsync):
                        return ApiResult<IReadOnlyList<BinBranchSummary>>.Success([depot]);
                    case nameof(IInventoryClient.GetStorageConditionsAsync):
                        return ApiResult<IReadOnlyList<StorageConditionInfo>>.Success([]);
                    case nameof(IInventoryClient.ResolveBinAsync):
                        await answers();
                        return ApiResult<BinInfo>.Success(shelf);
                    default:
                        throw new NotSupportedException(name);
                }
            }));
            services.AddSingleton(Fake.Of<ICatalogClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<UnitSummary>>.Success([]))));
            services.AddSingleton(Fake.Of<IStockClient>((_, _) => Task.FromResult<object>(ApiResult<BinContents>.Success(new BinContents(shelf, 0, [])))));
            services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["Aygıt yok."]))));
        });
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
