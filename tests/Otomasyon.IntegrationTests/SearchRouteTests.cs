using System.Globalization;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Navigation;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The top bar's search (issue 16b, K6 a): Enter opens Raf Sorgula for a shelf label, the screen whose title was typed in
/// full, otherwise Ürün Ara (with <c>ac=1</c>: a single card opens its detail). Typing suggests up to five screen titles
/// the user can see. Turkish letters match the Turkish way whatever the culture the code runs in. Pure.
/// </summary>
public sealed class SearchRouteTests
{
    private static readonly IReadOnlyList<ScreenEntry> Screens = ScreenCatalog.All;

    [Theory]
    [InlineData("B:DEPO1:AA01", "/raf-sorgula?etiket=B%3ADEPO1%3AAA01")]
    [InlineData("b:magaza:ab01", "/raf-sorgula?etiket=B%3AMAGAZA%3AAB01")]
    [InlineData("  B:DEPO1:AA01  ", "/raf-sorgula?etiket=B%3ADEPO1%3AAA01")]
    public void A_shelf_label_opens_raf_sorgula(string text, string route)
    {
        Assert.Equal(route, SearchRoute.For(text, Screens));
    }

    [Fact]
    public void A_label_is_upper_cased_the_invariant_way_in_a_turkish_culture()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
        try
        {
            Assert.Equal("/raf-sorgula?etiket=B%3AIZMIR%3AAB01", SearchRoute.For("b:izmir:ab01", Screens));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData("stok durumu", "/stok-durumu")]
    [InlineData("SAYIM FARKLARI", "/sayim/farklar")]
    [InlineData("hızlı işlem", "/hizli-islem")]
    [InlineData("HIZLI İŞLEM", "/hizli-islem")]
    [InlineData("  Raf İçeriği ", "/raf-icerigi")]
    public void A_screen_title_typed_in_full_opens_the_screen(string text, string route)
    {
        Assert.Equal(route, SearchRoute.For(text, Screens));
    }

    [Theory]
    [InlineData("stok", "/urun-ara?q=stok&ac=1")]
    [InlineData("RLM-000123", "/urun-ara?q=RLM-000123&ac=1")]
    [InlineData("6205 2rs", "/urun-ara?q=6205%202rs&ac=1")]
    [InlineData("B:MAGAZA", "/urun-ara?q=B%3AMAGAZA&ac=1")]
    public void Anything_else_searches_products(string text, string route)
    {
        Assert.Equal(route, SearchRoute.For(text, Screens));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void An_empty_box_goes_nowhere(string? text)
    {
        Assert.Null(SearchRoute.For(text, Screens));
    }

    [Fact]
    public void Without_the_product_search_only_screens_and_labels_lead_somewhere()
    {
        Assert.Null(SearchRoute.For("6205", Screens, canSearchProducts: false));
        Assert.Equal("/stok-durumu", SearchRoute.For("Stok Durumu", Screens, canSearchProducts: false));
        Assert.Equal("/raf-sorgula?etiket=B%3ADEPO1%3AAA01", SearchRoute.For("B:DEPO1:AA01", Screens, canSearchProducts: false));
        Assert.Equal("/urun-ara?q=B%3ADEPO1%3AAA01&ac=1", SearchRoute.For("B:DEPO1:AA01", Screens, canQueryBins: false));
        Assert.Null(SearchRoute.For("B:DEPO1:AA01", Screens, canSearchProducts: false, canQueryBins: false));
    }

    [Fact]
    public void Text_over_100_characters_is_cut()
    {
        var route = SearchRoute.For(new string('a', 150), Screens);

        Assert.Equal($"/urun-ara?q={new string('a', 100)}&ac=1", route);
    }

    [Fact]
    public void Typing_suggests_at_most_five_screens_the_user_can_see_in_catalog_order()
    {
        var all = SearchRoute.Suggest("ra", Screens);
        var some = SearchRoute.Suggest("sayım", Screens);

        Assert.Equal(5, all.Count);
        Assert.Equal(["Raf Sayımı", "Sayım Farkları"], some.Select(e => e.Title));
        Assert.Empty(SearchRoute.Suggest(" ", Screens));
    }

    [Fact]
    public void Turkish_titles_match_in_any_case_the_turkish_way()
    {
        ScreenEntry[] screens =
        [
            new("izgara", "Izgara Ayarları", "/izgara", string.Empty, ScreenGroup.Tanimlar, ScreenKind.Screen, _ => true),
            new("is-emirleri", "İş Emirleri", "/is-emirleri", string.Empty, ScreenGroup.Stok, ScreenKind.Screen, _ => true),
        ];
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            Assert.Equal(["Izgara Ayarları"], SearchRoute.Suggest("ızgara", screens).Select(e => e.Title));
            Assert.Equal(["İş Emirleri"], SearchRoute.Suggest("iş", screens).Select(e => e.Title));
            Assert.Equal("/is-emirleri", SearchRoute.For("İŞ EMİRLERİ", screens));
            Assert.Equal("/izgara", SearchRoute.For("ızgara ayarları", screens));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void The_user_menu_names_the_device_and_its_channel()
    {
        Assert.Equal("Cihaz: Tezgâh · Telefon", ShellTexts.DeviceLine(new CurrentDeviceResponse(Guid.NewGuid(), "Tezgâh", Channels.Phone, null)));
        Assert.Equal("Cihaz: Muhasebe · Bilgisayar", ShellTexts.DeviceLine(new CurrentDeviceResponse(Guid.NewGuid(), "Muhasebe", Channels.Computer, null)));
        Assert.Null(ShellTexts.DeviceLine(new CurrentDeviceResponse(null, null, Channels.None, null)));
        Assert.Null(ShellTexts.DeviceLine(null));
    }
}
