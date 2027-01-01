using MudBlazor;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Web.Ui.Navigation;

namespace Otomasyon.Desktop.Tests.Core;

public sealed class TabLabelTests
{
    [Theory]
    [InlineData("Sipariş S-27-00012", "/siparisler/0193a5d2", "Sipariş S-27-00012")]
    [InlineData("Otomasyon Ayarları", "/siparisler", "Otomasyon Ayarları")]
    [InlineData("Otomasyon", "/siparisler", "Siparişler ve Ayırmalar")]
    [InlineData("", "/siparisler?durum=toplanacak", "Siparişler ve Ayırmalar")]
    [InlineData("  ", "/siparisler/0193a5d2", "Siparişler ve Ayırmalar")]
    [InlineData(null, "/siparisler/", "Siparişler ve Ayırmalar")]
    [InlineData("0.0.0.1/siparisler", "/siparisler", "Siparişler ve Ayırmalar")]
    [InlineData("Otomasyon", "/", "Ana Sayfa")]
    [InlineData(null, "/?ne=olursa", "Ana Sayfa")]
    [InlineData(null, "/gorevler", "Görevler")]
    [InlineData("Otomasyon", "/Gorevler/?durum=acik", "Görevler")]
    [InlineData(null, "/siparislerim", "Sayfa")]
    public void A_tab_is_called_as_its_page_or_as_the_screen_the_page_belongs_to(string? pageTitle, string address, string title) =>
        Assert.Equal(title, TabLabel.Title(pageTitle, address));

    [Fact]
    public void Its_icon_is_the_one_of_the_screen_with_the_longest_route_that_matches()
    {
        Assert.Equal(Of("/siparisler"), TabLabel.Icon("/siparisler"));
        Assert.Equal(Of("/siparisler"), TabLabel.Icon("/siparisler/yeni?urun=5"));
        Assert.Equal(Of("/sayim"), TabLabel.Icon("/sayim/tam/0193a5d2"));
        Assert.Equal(Of("/sayim/farklar"), TabLabel.Icon("/Sayim/Farklar/"));
        Assert.Equal(Icons.Material.Filled.Home, TabLabel.Icon("/"));
        Assert.Equal(Icons.Material.Filled.PendingActions, TabLabel.Icon("/gorevler"));
        Assert.Equal(Icons.Material.Filled.InsertDriveFile, TabLabel.Icon("/siparislerim"));
        Assert.NotEqual(Of("/sayim"), Of("/sayim/farklar"));
    }

    [Fact]
    public void Every_screen_of_the_menu_has_its_own_name_and_icon_before_its_page_is_there() => Assert.All(ScreenCatalog.All, screen =>
    {
        Assert.Equal(screen.Title, TabLabel.Title(pageTitle: null, screen.Route));
        Assert.Equal(DesktopIcons.For(screen), TabLabel.Icon(screen.Route));
    });

    [Theory]
    [InlineData("/", true)]
    [InlineData("/stok-durumu", true)]
    [InlineData("/hareketler?urun=5&donus=//baska.ornek", true)]
    [InlineData("", false)]
    [InlineData("stok-durumu", false)]
    [InlineData(" /stok-durumu", false)]
    [InlineData("?urun=5", false)]
    [InlineData("https://baska.ornek/", false)]
    [InlineData("https://0.0.0.1/stok-durumu", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("//baska.ornek", false)]
    [InlineData("/\\baska.ornek", false)]
    [InlineData("\\\\baska\\paylasim", false)]
    [InlineData("/\t/baska.ornek", false)]
    [InlineData("/\r\n/baska.ornek", false)]
    public void Only_a_path_of_the_app_is_an_address(string address, bool isInApp) => Assert.Equal(isInApp, TabAddress.IsInApp(address));

    private static string Of(string route) => DesktopIcons.For(ScreenCatalog.All.Single(screen => screen.Route == route));
}
