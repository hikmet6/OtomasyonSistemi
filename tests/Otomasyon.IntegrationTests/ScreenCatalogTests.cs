using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Web.Ui.Crm;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Navigation;
using Otomasyon.Web.Ui.Pending;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The one list of screens the menu, the home tiles, the top-bar search and the favorites read (issue 16b, K1): routes and
/// permissions agree with the pages, and the rules are the menu's of 16a, moved. The last test feeds the catalog the real
/// <c>/api/auth/me</c> answer of each channel.
/// </summary>
public sealed class ScreenCatalogTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string[] AllKeys = [.. AllPermissionKeys()];

    [Fact]
    public void Keys_and_routes_are_unique_and_keys_are_favorite_keys()
    {
        var entries = ScreenCatalog.All;

        Assert.Equal(entries.Count, entries.Select(e => e.Key).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(entries.Count, entries.Select(e => e.Route).Distinct(StringComparer.Ordinal).Count());
        Assert.All(entries, e => Assert.True(FavoriteRules.IsValidKey(e.Key), $"{e.Key} cannot be stored as a favorite."));
        Assert.All(entries, e => Assert.False(string.IsNullOrWhiteSpace(e.Title)));
    }

    [Fact]
    public void Every_route_is_a_page_of_the_ui_without_parameters()
    {
        var pages = PageRoutes();

        Assert.All(ScreenCatalog.All, e => Assert.True(pages.ContainsKey(e.Route), $"{e.Key}: {e.Route} is no @page route"));
        Assert.All(ScreenCatalog.All, e => Assert.DoesNotContain("{", e.Route, StringComparison.Ordinal));
    }

    [Fact]
    public void An_entry_is_hidden_without_the_permission_its_page_requires()
    {
        var pages = PageRoutes();
        foreach (var entry in ScreenCatalog.All)
        {
            var policy = pages[entry.Route].GetCustomAttributes<AuthorizeAttribute>().Select(a => a.Policy).SingleOrDefault(p => p is not null);
            if (policy is null || !policy.StartsWith(PermissionPolicy.Prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var required = policy[PermissionPolicy.Prefix.Length..];
            Assert.True(entry.Visible(_ => true), $"{entry.Key} is hidden with every permission");
            Assert.False(entry.Visible(k => k != required), $"{entry.Key} shows without {required}");
        }
    }

    [Fact]
    public void Only_the_notifications_show_without_permissions_and_everything_with_all()
    {
        Assert.Equal(["bildirimler"], ScreenCatalog.VisibleTo(_ => false).Select(e => e.Key));
        Assert.Equal(ScreenCatalog.All.Count, ScreenCatalog.VisibleTo(AllKeys.Contains).Count());
    }

    /// <summary>The menu marks a link on the pages under it too, unless another screen of the menu lives there.</summary>
    [Fact]
    public void Cari_Kartlar_stays_lit_on_a_company_card()
    {
        var list = ScreenCatalog.Find("cari-kartlar")!;

        Assert.StartsWith(list.Route + "/", CrmTexts.CardAddress(Guid.NewGuid()), StringComparison.Ordinal);
        Assert.False(ScreenCatalog.MatchesExactly(list));
        Assert.True(ScreenCatalog.MatchesExactly(ScreenCatalog.Find("sayim")!));
    }

    /// <summary>One row per condition of 16a's menu: the keys that show the entry, and that one key less hides it.</summary>
    private static readonly (string Key, string[] Needed)[] Rules =
    [
        ("urun-ara", [CatalogPermissions.ProductsView]),
        ("raf-sorgula", [InventoryPermissions.BinsView, InventoryPermissions.StockView]),
        ("hizli-islem", [InventoryPermissions.BinsView, InventoryPermissions.StockView, InventoryPermissions.StockExitSell]),
        ("sayim", [InventoryPermissions.BinsView, InventoryPermissions.StockView, InventoryPermissions.CountsView]),
        ("sayim-farklar", [InventoryPermissions.BinsView, InventoryPermissions.StockView, InventoryPermissions.CountsDifferences]),
        ("bulunamayanlar", [InventoryPermissions.BinsView, InventoryPermissions.StockView, InventoryPermissions.CountsDifferences]),
        ("hareketler", [InventoryPermissions.MovementsView]),
        ("stok-durumu", [InventoryPermissions.StockView]),
        ("raf-icerigi", [InventoryPermissions.StockView]),
        ("min-maks-raporu", [InventoryPermissions.StockView]),
        ("hareketsiz-stok", [InventoryPermissions.StockView]),
        ("acik-muhafaza", [InventoryPermissions.StockView]),
        ("alim-onerisi", [InventoryPermissions.PurchaseSuggestionView]),
        ("urun-kartlari", [CatalogPermissions.ProductsView]),
        ("ana-kodlar", [CatalogPermissions.ProductsView]),
        ("stok-giris", [InventoryPermissions.BinsView, InventoryPermissions.StockView, InventoryPermissions.StockEntryAdjust]),
        ("stok-cikis", [InventoryPermissions.BinsView, InventoryPermissions.StockView, InventoryPermissions.ReservationsCreate]),
        ("raf-tasi", [InventoryPermissions.BinsView, InventoryPermissions.StockView, InventoryPermissions.StockMoveCorrect]),
        ("muhafaza-degistir", [InventoryPermissions.BinsView, InventoryPermissions.StockView, InventoryPermissions.StockConditionChange]),
        ("hasarli", [InventoryPermissions.BinsView, InventoryPermissions.StockView, InventoryPermissions.DamagedRestore]),
        ("mal-kabul", [InventoryPermissions.ReceivingView]),
        ("uyusmazliklar", [InventoryPermissions.ReceivingView]),
        ("raflama-listeleri", [PutawayPermissions.View]),
        ("rafa-geri-al", [InventoryPermissions.BinsView, InventoryPermissions.StockView, InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCancel]),
        ("toplama-listeleri", [PickListPermissions.View]),
        ("transferler", [TransferPermissions.View]),
        ("ikmal", [TransferPermissions.Create, InventoryPermissions.StockView]),
        ("ayrilanlar", [InventoryPermissions.ReservationsView]),
        ("gidecekler", [InventoryPermissions.ReservationsView]),
        ("dagitim", [InventoryPermissions.ReservationsView]),
        ("teslim-fisleri", [DeliveryNotePermissions.View]),
        ("teklifler", [CrmPermissions.QuotesView]),
        ("cari-kartlar", [PartiesPermissions.PartiesView]),
        ("musteri-urun", [InventoryPermissions.MovementsView]),
        ("urun-musteri", [InventoryPermissions.MovementsView]),
        ("esdeger-satis", [InventoryPermissions.MovementsView]),
        ("suresi-dolan-ayirmalar", [InventoryPermissions.ReservationsView]),
        ("ek-kod-sozlugu", [CatalogPermissions.EquivalenceView]),
        ("sinif-iliskileri", [CatalogPermissions.EquivalenceView]),
        ("ana-kod-esleri", [CatalogPermissions.EquivalenceView]),
        ("kart-istisnalari", [CatalogPermissions.EquivalenceView]),
        ("esdeger-gruplari", [CatalogPermissions.EquivalenceView]),
        ("tanimsiz-ekler", [CatalogPermissions.EquivalenceView]),
        ("lokasyonlar", [OrganizationPermissions.BranchesView]),
        ("raflar", [InventoryPermissions.BinsView]),
        ("muhafaza-durumlari", [InventoryPermissions.StockView]),
        ("gerekceler", [InventoryPermissions.StockView]),
        ("kategoriler", [CatalogPermissions.ProductsView]),
        ("kayis-profilleri", [CatalogPermissions.ProductsView]),
        ("markalar", [CatalogPermissions.ProductsView]),
        ("birimler", [CatalogPermissions.ProductsView]),
        ("excel", [InventoryPermissions.OpeningStockImport]),
        ("kullanicilar", [IdentityPermissions.UsersView]),
        ("kisisel-izinler", [IdentityPermissions.UsersView]),
        ("roller", [IdentityPermissions.RolesManage]),
        ("cihazlar", [IdentityPermissions.DevicesView]),
        ("zamanlanmis-isler", [JobsPermissions.Manage]),
        ("genel-kur", [OrganizationPermissions.RatesManage]),
        ("firma-bilgileri", [OrganizationPermissions.CompanyManage]),
        ("teklif-ayarlari", [CrmPermissions.QuoteSettingsManage]),
        ("bildirimler", []),
    ];

    public static TheoryData<string, string[]> MenuRules
    {
        get
        {
            var data = new TheoryData<string, string[]>();
            foreach (var (key, needed) in Rules)
            {
                data.Add(key, needed);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(MenuRules))]
    public void Each_entry_keeps_the_menu_rule_of_16a(string key, string[] needed)
    {
        var entry = Assert.Single(ScreenCatalog.All, e => e.Key == key);

        Assert.True(entry.Visible(needed.Contains), $"{key} hidden with {string.Join(", ", needed)}");
        foreach (var missing in needed)
        {
            Assert.False(entry.Visible(k => k != missing && needed.Contains(k)), $"{key} shows without {missing}");
        }
    }

    [Fact]
    public void Every_entry_has_a_menu_rule_row()
    {
        Assert.Equal(
            ScreenCatalog.All.Select(e => e.Key).Order(StringComparer.Ordinal),
            Rules.Select(row => row.Key).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("hizli-islem", new[] { InventoryPermissions.StockExitSell, InventoryPermissions.StockExitWaste, InventoryPermissions.StockExitInternalUse, InventoryPermissions.DamagedMark, InventoryPermissions.StockMoveMove, InventoryPermissions.ReservationsCreate })]
    [InlineData("stok-giris", new[] { InventoryPermissions.StockEntryCreate, InventoryPermissions.StockEntryAdjust })]
    [InlineData("stok-cikis", new[] { InventoryPermissions.StockExitSell, InventoryPermissions.ReservationsCreate, InventoryPermissions.StockExitWaste, InventoryPermissions.StockExitInternalUse })]
    [InlineData("raf-tasi", new[] { InventoryPermissions.StockMoveMove, InventoryPermissions.StockMoveCorrect })]
    [InlineData("hasarli", new[] { InventoryPermissions.DamagedMark, InventoryPermissions.DamagedRestore, InventoryPermissions.StockExitWaste })]
    public void An_operation_shows_for_any_of_its_permissions_with_the_bins_and_stock_views(string key, string[] anyOf)
    {
        var entry = Assert.Single(ScreenCatalog.All, e => e.Key == key);
        foreach (var one in anyOf)
        {
            string[] granted = [InventoryPermissions.BinsView, InventoryPermissions.StockView, one];
            Assert.True(entry.Visible(granted.Contains), $"{key} hidden with {one}");
        }

        Assert.False(entry.Visible(k => k is InventoryPermissions.BinsView or InventoryPermissions.StockView));
    }

    /// <summary>T2-09: a transfer's goods are put back by who may send, an order's by who may cancel.</summary>
    [Fact]
    public void Rafa_geri_al_shows_for_who_may_put_back_an_order_or_a_transfer()
    {
        var entry = Assert.Single(ScreenCatalog.All, e => e.Key == "rafa-geri-al");
        string[] reads = [InventoryPermissions.BinsView, InventoryPermissions.StockView, InventoryPermissions.ReservationsView];

        Assert.True(entry.Visible(k => reads.Contains(k) || k == TransferPermissions.Create));
        Assert.True(entry.Visible(k => reads.Contains(k) || k == InventoryPermissions.ReservationsCancel));
        Assert.False(entry.Visible(k => reads.Contains(k) || k == InventoryPermissions.ReservationsDeliver));
        Assert.Equal(("Rafa Geri Al", ScreenGroup.DepoIslemleri), (entry.Title, entry.Group));

        // A document's link asks for the right to that kind of document.
        Assert.Equal((true, false), (May(InventoryPermissions.ReservationsCancel, DocumentKind.CustomerOrder), May(InventoryPermissions.ReservationsCancel, DocumentKind.Transfer)));
        Assert.Equal((false, true), (May(TransferPermissions.Create, DocumentKind.CustomerOrder), May(TransferPermissions.Create, DocumentKind.Transfer)));
        bool May(string right, DocumentKind kind) => ScreenCatalog.CanPutBack(k => reads.Contains(k) || k == right, kind);
    }

    [Fact]
    public void The_excel_tile_shows_for_any_import_key_only()
    {
        var excel = Assert.Single(ScreenCatalog.All, e => e.Key == "excel");

        Assert.All(ExcelMenu.ImportKeys, key => Assert.True(excel.Visible(k => k == key), key));
        Assert.False(excel.Visible(k => !ExcelMenu.ImportKeys.Contains(k)));
    }

    [Fact]
    public void The_reports_are_those_of_issue_15_and_12_the_discrepancies_of_t2_01_what_was_not_found_of_t2_05_the_levels_of_t2_07_the_six_of_t2_11_and_what_to_buy_of_t2_12()
    {
        Assert.Equal(
            ["acik-muhafaza", "alim-onerisi", "bulunamayanlar", "esdeger-satis", "hareketler", "hareketsiz-stok", "min-maks-raporu", "musteri-urun", "raf-icerigi",
                "sayim-farklar", "stok-durumu", "suresi-dolan-ayirmalar", "urun-musteri", "uyusmazliklar"],
            ScreenCatalog.All.Where(e => e.Kind == ScreenKind.Report).Select(e => e.Key).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Groups_come_in_the_plans_order_and_an_empty_group_is_left_out()
    {
        var groups = ScreenCatalog.Groups(k => k == InventoryPermissions.ReservationsView || k == IdentityPermissions.DevicesView);

        Assert.Equal([ScreenGroup.Musteri, ScreenGroup.Sistem], groups.Select(g => g.Group));
        Assert.Equal(["cihazlar", "bildirimler"], groups[1].Entries.Select(e => e.Key));
        Assert.Equal(
            [ScreenGroup.Stok, ScreenGroup.DepoIslemleri, ScreenGroup.Musteri, ScreenGroup.Esdegerlik, ScreenGroup.Tanimlar, ScreenGroup.Sistem],
            ScreenCatalog.Groups(AllKeys.Contains).Select(g => g.Group));
        Assert.Equal("Depo işlemleri", ScreenCatalog.GroupTitle(ScreenGroup.DepoIslemleri));
    }

    [Fact]
    public async Task The_phone_and_the_computer_see_the_tiles_of_their_own_channel()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        using var createdRole = await admin.PostAsJsonAsync("/api/roles", new CreateRoleRequest("Kanal Kutucuk Rolü"), Ct);
        var role = (await createdRole.Content.ReadFromJsonAsync<RoleSummary>(Ct))!;
        using var grants = await admin.PutAsJsonAsync($"/api/roles/{role.Id}/permissions", new SetRolePermissionsRequest(
        [
            new(IdentityPermissions.Login, Channels.All),
            new(CatalogPermissions.ProductsView, Channels.Phone),
            new(InventoryPermissions.StockView, Channels.Computer),
        ]), Ct);
        Assert.Equal(HttpStatusCode.NoContent, grants.StatusCode);
        var user = await TestUsers.CreateAsync(admin, "kanal.kutucuk", []);
        using var assign = await admin.PutAsJsonAsync($"/api/users/{user.Id}/roles", new SetUserRolesRequest([role.Id]), Ct);
        Assert.Equal(HttpStatusCode.NoContent, assign.StatusCode);
        using var member = await factory.SignedInAsync("kanal.kutucuk", TestUsers.Password);

        var phone = await PermissionsAsync(member, Channels.Phone);
        var computer = await PermissionsAsync(member, Channels.Computer);
        var onPhone = ScreenCatalog.VisibleTo(phone.Contains).Select(e => e.Key).ToList();
        var onComputer = ScreenCatalog.VisibleTo(computer.Contains).Select(e => e.Key).ToList();

        Assert.Equal(
            ["urun-ara", "urun-kartlari", "ana-kodlar", "kategoriler", "kayis-profilleri", "markalar", "birimler", "bildirimler"],
            onPhone);
        Assert.Contains("stok-durumu", onComputer);
        Assert.DoesNotContain("urun-ara", onComputer);
        Assert.DoesNotContain("stok-durumu", onPhone);
        Assert.Equal(["stok-durumu", "raf-icerigi", "min-maks-raporu", "hareketsiz-stok", "acik-muhafaza", "muhafaza-durumlari", "gerekceler", "bildirimler"], onComputer);
    }


    [Fact]
    public void Gorevler_needs_a_signed_in_user_and_stays_out_of_the_menu_and_the_tiles()
    {
        var page = PageRoutes()[PendingRoutes.Tasks];

        Assert.NotEmpty(page.GetCustomAttributes<AuthorizeAttribute>());
        Assert.DoesNotContain(ScreenCatalog.All, entry => entry.Route == PendingRoutes.Tasks);
    }

    private static async Task<IReadOnlyList<string>> PermissionsAsync(HttpClient client, Channels channel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        request.Headers.Add(HeaderRequestChannel.Header, channel.ToString());
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CurrentUserResponse>(Ct))!.Permissions;
    }

    /// <summary>The <c>@page</c> routes of the shared UI and the page each belongs to.</summary>
    private static Dictionary<string, Type> PageRoutes() =>
        typeof(ScreenCatalog).Assembly.GetTypes()
            .SelectMany(type => type.GetCustomAttributes<RouteAttribute>().Select(route => (route.Template, type)))
            .ToDictionary(p => p.Template, p => p.type, StringComparer.Ordinal);

    /// <summary>Every permission key the contracts define (the constants of the *Permissions classes).</summary>
    private static IEnumerable<string> AllPermissionKeys() =>
        new[] { typeof(IdentityPermissions), typeof(CatalogPermissions), typeof(InventoryPermissions), typeof(PutawayPermissions), typeof(PickListPermissions), typeof(TransferPermissions), typeof(DeliveryNotePermissions), typeof(OrganizationPermissions), typeof(PartiesPermissions), typeof(CrmPermissions), typeof(JobsPermissions) }
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!);
}
