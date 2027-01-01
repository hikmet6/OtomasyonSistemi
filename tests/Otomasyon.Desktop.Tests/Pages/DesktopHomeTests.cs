using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Desktop.Pages;
using Otomasyon.IntegrationTests;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Auth;
using Otomasyon.Web.Ui.Favorites;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Navigation;
using Otomasyon.Web.Ui.Preferences;

namespace Otomasyon.Desktop.Tests.Pages;

/// <summary>The home view of the desktop app: the screens as icons, their stars, and the panels below. What waits has tests of its own.</summary>
public sealed class DesktopHomeTests
{
    private const string AddProductSearch = "Favorilere ekle: Ürün Ara";
    private const string RemoveProductSearch = "Favorilerden çıkar: Ürün Ara";

    [Fact]
    public async Task Everything_the_person_may_see_is_there_in_the_groups_of_the_menu()
    {
        string[] permissions = [CatalogPermissions.ProductsView, InventoryPermissions.StockView];
        await using var screen = Stage(new StageFavorites(), permissions: permissions);

        var html = await screen.HtmlAsync(await ShowAsync(screen));

        var visible = ScreenCatalog.Groups(permissions.Contains);
        Assert.Equal(RoutesFor(permissions), Routes(html));
        // A group without a screen for this person has no heading either.
        Assert.Equal(visible.Select(group => (group.Group.ToString(), ScreenCatalog.GroupTitle(group.Group))),
            Regex.Matches(html, """<section data-group="([^"]+)" aria-labelledby="(group-\w+)">\s*<h2 id="\2">([^<]+)</h2>""").Select(match => (match.Groups[1].Value, match.Groups[3].Value)));
        Assert.DoesNotContain("data-group=\"Esdegerlik\"", html, StringComparison.Ordinal);
    }

    /// <summary>In the browser another sign-in loads the page anew. Here the window signs the person in again, and this view stays open all day.</summary>
    [Fact]
    public async Task After_another_sign_in_the_screens_are_those_of_the_permissions_now()
    {
        var person = new StagePerson(CatalogPermissions.ProductsView);
        await using var screen = Stage(new StageFavorites(), person: person);
        var home = await screen.ShowAsync<CascadingAuthenticationState>(new() { [nameof(CascadingAuthenticationState.ChildContent)] = Home });
        Assert.Equal(RoutesFor(CatalogPermissions.ProductsView), Routes(await screen.HtmlAsync(home)));

        await screen.RunAsync(() => person.SignInAgainAsync(InventoryPermissions.StockView));

        Assert.Equal(RoutesFor(InventoryPermissions.StockView), Routes(await screen.HtmlAsync(home)));
    }

    [Fact]
    public async Task The_search_has_the_keyboard()
    {
        await using var screen = Stage(new StageFavorites());

        await ShowAsync(screen);

        Assert.True(Assert.Single(screen.Parts<GlobalSearch>()).AutoFocus);
    }

    [Fact]
    public async Task A_star_is_set_and_taken_back_on_the_server()
    {
        var server = new StageFavorites();
        await using var screen = Stage(server);
        var home = await ShowAsync(screen);
        Assert.Equal(PageTexts.NoFavorites, await PanelAsync(screen, home, PageTexts.FavoriteScreens));

        await screen.PressAsync(AddProductSearch);

        Assert.Equal([new FavoriteItem(FavoriteKind.Screen, "urun-ara")], server.Stored);
        Assert.Contains($"aria-pressed=\"true\" aria-label=\"{RemoveProductSearch}\"", await screen.HtmlAsync(home), StringComparison.Ordinal);
        Assert.Equal("Ürün Ara", await PanelAsync(screen, home, PageTexts.FavoriteScreens));

        await screen.PressAsync(RemoveProductSearch);
        Assert.Empty(server.Stored);
        Assert.Equal(PageTexts.NoFavorites, await PanelAsync(screen, home, PageTexts.FavoriteScreens));
    }

    [Fact]
    public async Task A_star_the_server_refuses_goes_out_again_and_says_why()
    {
        var server = new StageFavorites();
        await using var screen = Stage(server);
        var home = await ShowAsync(screen);
        server.Refusal = FavoriteRules.LimitMessage;

        await screen.PressAsync(AddProductSearch);

        Assert.Contains($"aria-pressed=\"false\" aria-label=\"{AddProductSearch}\"", await screen.HtmlAsync(home), StringComparison.Ordinal);
        Assert.Equal(FavoriteRules.LimitMessage, Assert.Single(screen.Service<ISnackbar>().ShownSnackbars).Message);
    }

    [Fact]
    public async Task Favorites_stand_in_their_panel_in_the_order_they_were_added()
    {
        await using var screen = Stage(new StageFavorites(
            new(FavoriteKind.Screen, "ana-kodlar"), new(FavoriteKind.Report, "stok-durumu"), new(FavoriteKind.Screen, "urun-ara")),
            permissions: [CatalogPermissions.ProductsView, InventoryPermissions.StockView]);

        var home = await ShowAsync(screen);

        Assert.Equal("Ana Kodlar Ürün Ara", await PanelAsync(screen, home, PageTexts.FavoriteScreens));
        Assert.Equal("Stok Durumu", await PanelAsync(screen, home, PageTexts.FavoriteReports));
        Assert.Matches("""<li data-group="Stok">\s*<a class="desk-row" href="/stok-durumu">""", await screen.HtmlAsync(home));
    }

    /// <summary>They count toward the limit, so a person must be able to get rid of them, as on the web.</summary>
    [Fact]
    public async Task Favorites_that_cannot_be_shown_are_named_and_can_be_removed()
    {
        var server = new StageFavorites(new(FavoriteKind.Screen, "urun-ara"), new(FavoriteKind.Screen, "kaldirilan-ekran"), new(FavoriteKind.Report, "stok-durumu"));
        await using var screen = Stage(server);
        var home = await ShowAsync(screen);

        Assert.Equal($"Ürün Ara {FavoriteLists.HiddenText(1)} {PageTexts.RemoveHidden}", await PanelAsync(screen, home, PageTexts.FavoriteScreens));
        Assert.Equal($"{PageTexts.NoFavorites} {FavoriteLists.HiddenText(1)} {PageTexts.RemoveHidden}", await PanelAsync(screen, home, PageTexts.FavoriteReports));

        await screen.PressAsync(PageTexts.RemoveHidden, nth: 1);
        Assert.Equal(["urun-ara", "kaldirilan-ekran"], server.Stored.Select(favorite => favorite.Key));
        Assert.Equal(PageTexts.NoFavorites, await PanelAsync(screen, home, PageTexts.FavoriteReports));
    }

    /// <summary>The view stays open all day, so it must be able to ask again.</summary>
    [Fact]
    public async Task Favorites_that_could_not_be_read_are_asked_for_again()
    {
        var server = new StageFavorites(new FavoriteItem(FavoriteKind.Screen, "urun-ara")) { Refusal = "Sunucuya ulaşılamadı." };
        await using var screen = Stage(server);
        var home = await ShowAsync(screen);
        Assert.Equal($"Sunucuya ulaşılamadı. {PageTexts.TryAgain}", await PanelAsync(screen, home, PageTexts.FavoriteScreens));

        server.Refusal = null;
        await screen.PressAsync(PageTexts.TryAgain);

        Assert.Equal("Ürün Ara", await PanelAsync(screen, home, PageTexts.FavoriteScreens));
    }

    [Fact]
    public async Task The_panels_fold_and_stay_so_the_next_time()
    {
        var kept = new StagePreferences();
        await using var first = Stage(new StageFavorites(), kept);
        var home = await ShowAsync(first);
        Assert.False(Folded(await first.HtmlAsync(home)));

        await first.PressAsync(PageTexts.Panels);
        Assert.True(Folded(await first.HtmlAsync(home)));

        await using var second = Stage(new StageFavorites(), kept);
        Assert.True(Folded(await second.HtmlAsync(await ShowAsync(second))));

        await second.PressAsync(PageTexts.Panels);
        await using var third = Stage(new StageFavorites(), kept);
        Assert.False(Folded(await third.HtmlAsync(await ShowAsync(third))));
    }

    /// <summary>The arrow says it, and the panels are there or not.</summary>
    private static bool Folded(string html)
    {
        var said = Regex.Match(html, "aria-expanded=\"(true|false)\" aria-controls=\"desk-panels\"").Groups[1].Value;
        var hidden = Regex.Match(html, "<div id=\"desk-panels\" class=\"desk-panels\"( hidden)?>").Groups[1].Success;
        Assert.Equal(hidden ? "false" : "true", said);
        return hidden;
    }

    private static IEnumerable<string> RoutesFor(params string[] permissions) => ScreenCatalog.Groups(permissions.Contains).SelectMany(group => group.Entries).Select(entry => entry.Route);

    private static IEnumerable<string> Routes(string html) => Regex.Matches(html, """<li class="desk-screen">\s*<a href="([^"]+)">""").Select(match => match.Groups[1].Value);

    private static ComponentRenderer Stage(StageFavorites favorites, StagePreferences? preferences = null, string[]? permissions = null, AuthenticationStateProvider? person = null) =>
        PageStage.At("/", permissions ?? [CatalogPermissions.ProductsView], services =>
        {
            services.AddSingleton<IFavoritesClient>(favorites);
            services.AddSingleton<IPreferenceStore>(preferences ?? new StagePreferences());
            if (person is not null)
            {
                services.AddSingleton(person);
            }
        }, Guid.NewGuid());

    private static RenderFragment Home => page =>
    {
        page.OpenComponent<DesktopHome>(0);
        page.CloseComponent();
    };

    private static Task<HtmlRootComponent> ShowAsync(ComponentRenderer screen) => screen.ShowAsync<DesktopHome>([]);

    /// <summary>The words in the rows of a panel, or what stands there instead.</summary>
    private static async Task<string> PanelAsync(ComponentRenderer screen, HtmlRootComponent home, string title) =>
        PageStage.Words(Regex.Match(await screen.HtmlAsync(home), $"""(?s)<h2 id="panel-\w+">{title}</h2>.*?<div class="desk-panel-rows">(.*?)</section>""").Groups[1].Value);

    /// <summary>Stays the same person, whose permissions another sign-in changes.</summary>
    private sealed class StagePerson(string permission) : AuthenticationStateProvider
    {
        private Task<AuthenticationState> state = With(permission);

        public override Task<AuthenticationState> GetAuthenticationStateAsync() => state;

        public Task SignInAgainAsync(string permissionNow)
        {
            state = With(permissionNow);
            NotifyAuthenticationStateChanged(state);
            return state;
        }

        private static Task<AuthenticationState> With(string permission) =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity([new Claim(UserClaims.Permission, permission)], "test"))));
    }

    private sealed class StagePreferences : IPreferenceStore
    {
        private readonly Dictionary<string, string> kept = [];

        public Task<string?> ReadAsync(string key) => Task.FromResult(kept.GetValueOrDefault(key));

        public Task WriteAsync(string key, string text)
        {
            kept[key] = text;
            return Task.CompletedTask;
        }
    }
}
