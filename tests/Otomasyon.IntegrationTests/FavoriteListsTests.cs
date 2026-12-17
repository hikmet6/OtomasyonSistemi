using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Favorites;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Navigation;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// What the Favori Ekranlar and Favori Raporlar panels show (issue 16b, K4): the stored favorites the user can still see,
/// in the order added; a key the catalog lacks, or a screen the user lost, is left out but kept on the server. Pure.
/// </summary>
public sealed class FavoriteListsTests
{
    private static readonly string[] Everything = [CatalogPermissions.ProductsView, InventoryPermissions.StockView, InventoryPermissions.MovementsView,
        InventoryPermissions.ReservationsView, InventoryPermissions.BinsView, InventoryPermissions.StockEntryCreate];

    [Fact]
    public void A_key_the_catalog_does_not_know_is_left_out()
    {
        var lists = FavoriteLists.Resolve([Screen("urun-ara"), Screen("kaldirilan-ekran")], ScreenCatalog.All, Everything.Contains);

        Assert.Equal(["urun-ara"], lists.Screens.Select(e => e.Key));
    }

    [Fact]
    public void A_screen_the_user_cannot_see_is_left_out_and_comes_back_with_the_permission()
    {
        FavoriteItem[] stored = [Screen("ayrilanlar"), Report("stok-durumu")];

        var without = FavoriteLists.Resolve(stored, ScreenCatalog.All, k => k == InventoryPermissions.StockView);
        var with = FavoriteLists.Resolve(stored, ScreenCatalog.All, Everything.Contains);

        Assert.Empty(without.Screens);
        Assert.Equal(["stok-durumu"], without.Reports.Select(e => e.Key));
        Assert.Equal(["ayrilanlar"], with.Screens.Select(e => e.Key));
    }

    [Fact]
    public void The_order_added_is_kept_and_kinds_go_to_their_own_panel()
    {
        FavoriteItem[] stored = [Report("hareketler"), Screen("stok-giris"), Report("stok-durumu"), Screen("urun-ara")];

        var lists = FavoriteLists.Resolve(stored, ScreenCatalog.All, Everything.Contains);

        Assert.Equal(["stok-giris", "urun-ara"], lists.Screens.Select(e => e.Key));
        Assert.Equal(["hareketler", "stok-durumu"], lists.Reports.Select(e => e.Key));
    }

    [Fact]
    public void A_key_shows_once_and_only_under_the_kind_of_its_entry()
    {
        FavoriteItem[] stored = [Screen("urun-ara"), Screen("urun-ara"), Report("urun-ara"), Screen("stok-durumu")];

        var lists = FavoriteLists.Resolve(stored, ScreenCatalog.All, Everything.Contains);

        Assert.Equal(["urun-ara"], lists.Screens.Select(e => e.Key));
        Assert.Empty(lists.Reports);
    }

    [Fact]
    public void A_report_entry_stars_into_the_report_panel()
    {
        Assert.Equal(FavoriteKind.Report, FavoriteLists.KindOf(ScreenCatalog.Find("stok-durumu")!));
        Assert.Equal(FavoriteKind.Screen, FavoriteLists.KindOf(ScreenCatalog.Find("stok-giris")!));
    }

    [Fact]
    public void The_favorites_the_panels_cannot_show_are_listed_so_they_can_be_removed()
    {
        FavoriteItem[] stored = [Screen("urun-ara"), Screen("kaldirilan-ekran"), Screen("ayrilanlar"), Report("stok-durumu"), Report("urun-ara")];

        var hidden = FavoriteLists.Hidden(stored, ScreenCatalog.All, p => p == CatalogPermissions.ProductsView);

        Assert.Equal([Screen("kaldirilan-ekran"), Screen("ayrilanlar"), Report("stok-durumu"), Report("urun-ara")], hidden);
        Assert.Empty(FavoriteLists.Hidden([Screen("urun-ara")], ScreenCatalog.All, p => p == CatalogPermissions.ProductsView));
        Assert.Equal("2 favori şu an görünmüyor (yetki ya da ekran değişti); 24 sınırına sayılıyor.", FavoriteLists.HiddenText(2));
    }

    [Theory]
    [InlineData(false, "Favorilere ekle: Stok Giriş")]
    [InlineData(true, "Favorilerden çıkar: Stok Giriş")]
    public void The_star_names_its_screen(bool starred, string label)
    {
        Assert.Equal(label, FavoriteLists.StarLabel(ScreenCatalog.Find("stok-giris")!, starred));
    }

    private static FavoriteItem Screen(string key) => new(FavoriteKind.Screen, key);

    private static FavoriteItem Report(string key) => new(FavoriteKind.Report, key);
}
