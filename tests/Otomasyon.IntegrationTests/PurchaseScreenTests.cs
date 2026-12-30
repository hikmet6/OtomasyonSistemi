using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Navigation;
using Otomasyon.Web.Ui.Pages.Equivalence;
using Otomasyon.Web.Ui.Pages.Stock;
using Otomasyon.Web.Ui.Reports;

namespace Otomasyon.IntegrationTests;

/// <summary>Alım Önerisi (T2-12) as it is used; its client answers from <see cref="ReportDesk"/>.</summary>
public sealed class PurchaseScreenTests
{
    private const string Page = "/alim-onerisi";

    private static readonly string[] Buyer = [InventoryPermissions.PurchaseSuggestionView, InventoryPermissions.PurchaseSuggestionExport];

    private static readonly PurchaseStockParts Shelf = new(20, 0, 0, 0, 0, 0);

    private static PurchaseCard Card(string designation, string? brand = "SKF", bool active = true) =>
        new(Guid.NewGuid(), "RLM-" + designation, designation, brand, active, 5, 12.5m, 40, 2, Shelf);

    private static PurchaseSuggestionRow Row(string label, string unit = "Adet", string? key = null, PurchaseStockParts? stock = null, params PurchaseCard[] cards) =>
        new(key ?? "K:" + label, SaleGroupKind.Key, label, "Rulman", Guid.NewGuid(), unit, 5, 4.167m, 3.333m, 2, 6, stock ?? Shelf, 57, cards);

    private static Task<object> List(int total, params PurchaseSuggestionRow[] rows) => List(new PurchaseDataDays(30, 90, 365), total, rows);

    private static Task<object> List(PurchaseDataDays days, int total, params PurchaseSuggestionRow[] rows) =>
        Task.FromResult<object>(ApiResult<PurchaseSuggestionList>.Success(new(rows, total, days)));

    private static Task OnlySuggestedAsync(ReportDesk desk, bool only) =>
        desk.Screen.RunAsync(() => desk.Screen.Parts<MudSwitch<bool>>().Single(s => s.Label == "Yalnız önerilenler").ValueChanged.InvokeAsync(only));

    private static async Task<bool> IsOnAsync(ReportDesk desk) => Regex.Match(await desk.HtmlAsync(), "<input[^>]*role=\"switch\"[^>]*>").Value.Contains("aria-checked=\"true\"", StringComparison.Ordinal);

    /// <summary>What stands in the text box and in the two selects.</summary>
    private static (string? Text, Guid? Category, PurchaseSort Sort) Boxes(ReportDesk desk) => (
        desk.Screen.Parts<MudTextField<string>>().Single(t => t.Label == "Ara").GetState(t => t.Value), desk.Screen.Parts<CategorySelect>().Single().Value,
        desk.Screen.Parts<MudSelect<PurchaseSort>>().Single(s => s.Label == "Sıralama").GetState(s => s.Value));

    private static Task<object> Refused() => Task.FromResult<object>(ApiResult<PurchaseSuggestionList>.Failed(["Sunucu yanıt vermedi."]));

    private static Task SortAsync(ReportDesk desk, PurchaseSort sort) =>
        desk.Screen.RunAsync(() => desk.Screen.Parts<MudSelect<PurchaseSort>>().Single(s => s.Label == "Sıralama").ValueChanged.InvokeAsync(sort));

    [Fact]
    public void The_menu_shows_Alim_Onerisi_only_with_its_permission()
    {
        var entry = Assert.Single(ScreenCatalog.All, e => e.Key == "alim-onerisi");
        Assert.Equal(("Alım Önerisi", Page, ScreenGroup.Stok, ScreenKind.Report), (entry.Title, entry.Route, entry.Group, entry.Kind));
        Assert.Equal("acik-muhafaza", ScreenCatalog.All[ScreenCatalog.All.ToList().IndexOf(entry) - 1].Key);

        // Its figures are those of every location: to see the stock and the movements of one's own is not enough.
        Assert.False(entry.Visible(k => k is InventoryPermissions.StockView or InventoryPermissions.MovementsView or InventoryPermissions.PurchaseSuggestionExport));
        Assert.True(entry.Visible(k => k == InventoryPermissions.PurchaseSuggestionView));
    }

    [Fact]
    public async Task The_page_opens_with_only_suggested_and_keeps_its_filters_in_the_address()
    {
        var category = Guid.NewGuid();
        await using var desk = new ReportDesk(Page, [.. Buyer, CatalogPermissions.ProductsView]) { Answers = (_, _, _) => List(0), Remembered = ReportDesk.Depot.Id.ToString() };
        await desk.OpenAsync<PurchaseSuggestionPage>();
        Assert.Equal((nameof(IReportsClient.GetPurchaseSuggestionAsync), new PurchaseQuery(null, null, false, PurchaseSort.Suggestion), 0), desk.Asked.Single());
        Assert.True(await IsOnAsync(desk));
        Assert.Equal("sort=Suggestion", desk.Last<PurchaseQuery>().Filters());
        Assert.Empty(desk.Screen.Parts<ReportLocation>());

        await OnlySuggestedAsync(desk, false);
        await SortAsync(desk, PurchaseSort.Speed);
        await desk.Screen.RunAsync(() => desk.Screen.Parts<CategorySelect>().Single().ValueChanged.InvokeAsync(category));
        await desk.Screen.KeyAsync("Ara", "60 04");
        await desk.UntilAsync(() => desk.Asked.Count == 5);
        var filters = new PurchaseQuery("60 04", category, true, PurchaseSort.Speed);
        Assert.Equal(filters, desk.Last<PurchaseQuery>());
        Assert.Equal($"text=60%2004&categoryId={category}&all=true&sort=Speed", filters.Filters());

        // One character is no search yet: the server refuses it.
        await desk.Screen.TypeAsync("Ara", "6");
        Assert.Equal((5, filters), (desk.Asked.Count, desk.Last<PurchaseQuery>()));

        // A reload, or the browser's way back to this address, is the same list.
        await using var again = new ReportDesk(desk.Address, Buyer) { Answers = (_, _, _) => List(0) };
        await again.OpenAsync<PurchaseSuggestionPage>();
        Assert.Equal(filters, Assert.Single(again.Asked).Query);
        Assert.False(await IsOnAsync(again));

        // The category of the address, that this user has no box for, is a chip that drops it.
        Assert.Empty(again.Screen.Parts<CategorySelect>());
        await again.Screen.RunAsync(() => again.Screen.Parts<MudChip<string>>().Single().OnClose.InvokeAsync());
        Assert.Equal(filters with { CategoryId = null }, again.Last<PurchaseQuery>());

        // The boxes say what the list was asked by.
        await using var boxes = new ReportDesk(desk.Address, [.. Buyer, CatalogPermissions.ProductsView]) { Answers = (_, _, _) => List(0) };
        await boxes.OpenAsync<PurchaseSuggestionPage>();
        Assert.Equal(("60 04", category, PurchaseSort.Speed), Boxes(boxes));
        Assert.False(await IsOnAsync(boxes));
        await boxes.GoAsync(Page);
        await boxes.UntilAsync(() => boxes.Asked.Count == 2);
        Assert.Equal((null, null, PurchaseSort.Suggestion), Boxes(boxes));
        Assert.True(await IsOnAsync(boxes));
    }

    /// <summary>The menu's address has no filter: it opens the page anew, also over a list whose filters were all put back by hand.</summary>
    [Fact]
    public async Task The_menu_opens_the_page_anew()
    {
        await using var desk = new ReportDesk(Page, Buyer) { Answers = (_, _, _) => List(0) };
        await desk.OpenAsync<PurchaseSuggestionPage>();
        await OnlySuggestedAsync(desk, false);
        await OnlySuggestedAsync(desk, true);
        await desk.GoAsync(Page);
        await desk.UntilAsync(() => desk.Asked.Count == 4);
        Assert.Equal(new PurchaseQuery(), desk.Last<PurchaseQuery>());
    }

    [Theory]
    [InlineData(41, "Öneri 41 günlük satışa dayanıyor; 90 gün dolmadı.")]
    [InlineData(12, "Öneri 12 günlük satışa dayanıyor; 90 gün dolmadı. Ortalama 30 güne bölünerek hesaplandı.")]
    [InlineData(29, "Öneri 29 günlük satışa dayanıyor; 90 gün dolmadı. Ortalama 30 güne bölünerek hesaplandı.")]
    [InlineData(30, "Öneri 30 günlük satışa dayanıyor; 90 gün dolmadı.")]
    [InlineData(89, "Öneri 89 günlük satışa dayanıyor; 90 gün dolmadı.")]
    [InlineData(0, "Henüz satış yok; öneri yalnız bekleyen siparişlerden gelir.")]
    [InlineData(90, null)]
    public async Task The_page_says_how_many_days_the_suggestion_rests_on(int days, string? notice)
    {
        await using var desk = new ReportDesk(Page, Buyer) { Answers = (_, _, _) => List(new(Math.Min(30, days), days, days == 90 ? 120 : days), 1, Row("6004", cards: Card("6004"))) };
        await desk.OpenAsync<PurchaseSuggestionPage>();
        Assert.Contains(
            "Bütün lokasyonlar birlikte. Öneri = aylık ortalama satış (90 gün) × hedef ay + bekleyen sipariş − eldeki.", await desk.TextAsync(), StringComparison.Ordinal);
        Assert.Equal(notice is null ? [] : [notice], Regex.Matches(await desk.HtmlAsync(), "mud-alert-message[^>]*>([^<]*)<").Select(m => m.Groups[1].Value.Trim()));

        // With the 90 days full and the year not, the year's column says how many days it has.
        Assert.Equal(days == 90, (await desk.TextAsync()).Contains("Aylık satış 365 gün (120 gün)", StringComparison.Ordinal));
        desk.Answers = (_, _, _) => List(1, Row("6004", cards: Card("6004")));
        await SortAsync(desk, PurchaseSort.Code);
        Assert.Contains("Aylık satış 365 gün Hedef ay", await desk.TextAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_row_shows_the_parts_of_on_hand_and_the_cards_under_it()
    {
        await using var desk = new ReportDesk(Page, Buyer)
        {
            Answers = (_, _, _) => List(3,
                Row("6004 · MUHUR-2", stock: new(1234.5m, 4, 3, 2, 1, 6), cards: [Card("6004 2RS"), Card("6004-2RSR", "FAG", active: false), Card("6004 ZZ", brand: null)]),
                Row("6205", stock: new(8, 0, 0, 0, 0, 0), cards: Card("6205")), Row("6306", stock: new(0, 0, 0, 0, 0, 0), cards: Card("6306"))),
        };
        await desk.OpenAsync<PurchaseSuggestionPage>();
        var text = await desk.TextAsync();
        Assert.Contains("Ürün Birim Aylık satış 30 gün Aylık satış 90 gün Aylık satış 365 gün Hedef ay Bekleyen Eldeki Öneri", text, StringComparison.Ordinal);
        Assert.Contains(
            "6004 · MUHUR-2 Rulman Adet 5 4,167 3,333 2 6 "
            + "1242,5 Raf + Gelenler 1234,5 Tahsisli −4 Yolda 3 Gidecekler (transfer) 2 Rafa geri alınacak 1 Kontrolde 6 57 "
            + "6004 2RS · SKF RLM-6004 2RS Satış: 30 günde 5 · 90 günde 12,5 · 365 günde 40 · Eldeki 20 · Bekleyen 2 "
            + "6004-2RSR · FAG RLM-6004-2RSR Pasif Satış: 30 günde 5 · 90 günde 12,5 · 365 günde 40 · Eldeki 20 · Bekleyen 2 "
            + "6004 ZZ RLM-6004 ZZ Satış: ", text, StringComparison.Ordinal);

        // A part that is nothing is not said.
        Assert.Contains("6205 Rulman Adet 5 4,167 3,333 2 6 8 Raf + Gelenler 8 57 ", text, StringComparison.Ordinal);
        Assert.Contains("6306 Rulman Adet 5 4,167 3,333 2 6 0 57 ", text, StringComparison.Ordinal);
        Assert.Contains("3 satır", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The settings that a narrow window beside the menu needs; no room is measured here. The cards stand in a line of their own
    /// under the row, as wide as the table.
    /// </summary>
    [Fact]
    public async Task The_boxes_stand_two_in_a_line_and_the_nine_columns_have_close_cells()
    {
        await using var desk = new ReportDesk(Page, [.. Buyer, CatalogPermissions.ProductsView]) { Answers = (_, _, _) => List(1, Row("6004", cards: Card("6004"))) };
        await desk.OpenAsync<PurchaseSuggestionPage>();
        Assert.Equal(Enumerable.Repeat((12, 6, 0, 3), 4), desk.Screen.Parts<MudItem>().Select(i => (i.xs, i.sm, i.md, i.lg)));
        var table = desk.Screen.Parts<MudTable<PurchaseSuggestionRow>>().Single();
        Assert.Equal(("close-cells", Breakpoint.Sm), (table.Class, table.Breakpoint));
        Assert.Equal(9, desk.Screen.Parts<MudTh>().Count);
        Assert.Contains("colspan=\"9\"", await desk.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>The old rows and what was said of them are gone at once; an answer overtaken by another filter is dropped.</summary>
    [Fact]
    public async Task A_changed_filter_never_shows_the_old_list_as_new()
    {
        var late = new TaskCompletionSource<object>();
        await using var desk = new ReportDesk(Page, Buyer) { Answers = (_, _, _) => List(new(30, 41, 41), 1, Row("6004", cards: Card("6004"))) };
        await desk.OpenAsync<PurchaseSuggestionPage>();
        Assert.Contains("6004", await desk.TextAsync(), StringComparison.Ordinal);

        desk.Answers = (_, _, _) => late.Task;
        var older = OnlySuggestedAsync(desk, false);
        await desk.UntilAsync(() => desk.Asked.Count == 2);
        Assert.True(desk.Screen.Parts<MudTable<PurchaseSuggestionRow>>().Single().Loading);
        var text = await desk.TextAsync();
        Assert.DoesNotContain("6004", text, StringComparison.Ordinal);
        Assert.DoesNotContain("41 günlük", text, StringComparison.Ordinal);

        desk.Answers = (_, _, _) => List(1, Row("6205", cards: Card("6205")));
        await SortAsync(desk, PurchaseSort.Speed);
        late.SetResult(ApiResult<PurchaseSuggestionList>.Success(new([Row("6306", cards: Card("6306"))], 1, new(30, 90, 365))));
        await older;
        Assert.Equal(["6205"], desk.Screen.Parts<MudTable<PurchaseSuggestionRow>>().Single().Items!.Select(r => r.Label));
    }

    /// <summary>A bucket kept in two units is two rows; a row that moved to the next page meanwhile is shown once.</summary>
    [Fact]
    public async Task Daha_fazla_goster_appends_without_repeating()
    {
        var (kilos, pieces, other) = (Row("Gres EP2", "Kg", "G:gres"), Row("Gres EP2", "Adet", "G:gres"), Row("6004"));
        await using var desk = new ReportDesk(Page, Buyer) { Answers = (_, _, skip) => skip == 0 ? List(3, kilos) : List(3, kilos with { }, pieces, other) };
        await desk.OpenAsync<PurchaseSuggestionPage>();
        await desk.Screen.ClickAsync("Daha fazla göster (1 / 3)");
        Assert.Equal([0, 1], desk.Asked.Select(a => a.Skip));
        Assert.Equal([("Gres EP2", "Kg"), ("Gres EP2", "Adet"), ("6004", "Adet")], desk.Screen.Parts<MudTable<PurchaseSuggestionRow>>().Single().Items!.Select(r => (r.Label, r.BaseUnit)));
        Assert.DoesNotContain("Daha fazla göster", await desk.TextAsync(), StringComparison.Ordinal);
    }

    /// <summary>The list stays, and why nothing came is said beside the button, which cannot be pressed twice.</summary>
    [Fact]
    public async Task A_failed_second_page_speaks_beside_the_button_and_keeps_the_list()
    {
        var late = new TaskCompletionSource<object>();
        await using var desk = new ReportDesk(Page, Buyer) { Answers = (_, _, skip) => skip == 0 ? List(2, Row("6004")) : late.Task };
        await desk.OpenAsync<PurchaseSuggestionPage>();
        var pressed = desk.Screen.ClickAsync("Daha fazla göster (1 / 2)");
        await desk.UntilAsync(() => desk.Asked.Count == 2);
        Assert.True(desk.Screen.Button("Daha fazla göster (1 / 2)").Disabled);

        late.SetResult(await Refused());
        await pressed;
        Assert.Contains("Sunucu yanıt vermedi. Daha fazla göster (1 / 2)", await desk.TextAsync(), StringComparison.Ordinal);
        Assert.Equal(["6004"], desk.Screen.Parts<MudTable<PurchaseSuggestionRow>>().Single().Items!.Select(r => r.Label));

        desk.Answers = (_, _, _) => List(2, Row("6205"));
        await desk.Screen.ClickAsync("Daha fazla göster (1 / 2)");
        Assert.Equal(["6004", "6205"], desk.Screen.Parts<MudTable<PurchaseSuggestionRow>>().Single().Items!.Select(r => r.Label));
        Assert.DoesNotContain("Sunucu yanıt vermedi.", await desk.TextAsync(), StringComparison.Ordinal);
    }

    /// <summary>A search whose list is on the screen is not asked for twice; one that failed is.</summary>
    [Fact]
    public async Task The_same_text_is_asked_again_after_an_error()
    {
        await using var desk = new ReportDesk(Page, Buyer) { Answers = (_, query, _) => ((PurchaseQuery)query).Text is null ? List(0) : Refused() };
        await desk.OpenAsync<PurchaseSuggestionPage>();
        await desk.Screen.TypeAsync("Ara", "skf");
        await desk.UntilAsync(() => desk.Asked.Count == 2);
        Assert.Contains("Sunucu yanıt vermedi.", await desk.TextAsync(), StringComparison.Ordinal);

        desk.Answers = (_, _, _) => List(1, Row("6004"));
        await desk.Screen.TypeAsync("Ara", "skf ");
        await desk.UntilAsync(() => desk.Asked.Count == 3);
        Assert.Equal(new PurchaseQuery("skf"), desk.Last<PurchaseQuery>());
        Assert.DoesNotContain("Sunucu yanıt vermedi.", await desk.TextAsync(), StringComparison.Ordinal);

        await desk.Screen.TypeAsync("Ara", "skf");
        Assert.Equal(3, desk.Asked.Count);
    }

    [Fact]
    public async Task The_export_button_sends_the_same_filters()
    {
        await using var desk = new ReportDesk(Page + "?ara=skf&hepsi=true&siralama=Code", Buyer) { Answers = (_, _, _) => List(0) };
        await desk.OpenAsync<PurchaseSuggestionPage>();
        var export = desk.Screen.Parts<ExcelExportButton>().Single();
        Assert.Equal(("alim-onerisi", InventoryPermissions.PurchaseSuggestionExport, "text=skf&all=true&sort=Code"), (export.Key, export.Permission, export.Query!()));
        await OnlySuggestedAsync(desk, true);
        Assert.Equal(("text=skf&sort=Code", "text=skf&sort=Code"), (desk.Last<PurchaseQuery>().Filters(), export.Query!()));
    }

    /// <summary>Used before the page knows its filters, a box would write an address of its own over the one still being read (see the other reports).</summary>
    [Fact]
    public async Task The_boxes_wait_until_the_page_knows_its_filters()
    {
        var waits = new TaskCompletionSource();
        await using var desk = new ReportDesk(Page + "?siralama=Speed", [.. Buyer, CatalogPermissions.ProductsView]) { Answers = (_, _, _) => List(0), Lookups = waits.Task };
        var opened = await desk.BeginAsync<PurchaseSuggestionPage>();
        Assert.Equal((0, 4), await desk.BoxesAsync());
        Assert.True(desk.ExportIsOff());
        waits.SetResult();
        await opened();
        Assert.Equal((4, 0), await desk.BoxesAsync());
        Assert.False(desk.ExportIsOff());
        Assert.Equal(new PurchaseQuery(Sort: PurchaseSort.Speed), Assert.Single(desk.Asked).Query);
    }

    [Fact]
    public async Task Empty_and_error_states()
    {
        // The page has no location box, so it does not say that the locations could not be read.
        await using var desk = new ReportDesk(Page, Buyer) { Answers = (_, _, _) => List(0), BranchFailure = "Sunucuya ulaşılamadı." };
        await desk.OpenAsync<PurchaseSuggestionPage>();
        Assert.Contains("Alım önerilen ürün yok.", await desk.TextAsync(), StringComparison.Ordinal);
        Assert.DoesNotContain("Lokasyonlar okunamadı", await desk.TextAsync(), StringComparison.Ordinal);
        await OnlySuggestedAsync(desk, false);
        Assert.Contains("Kayıt yok.", await desk.TextAsync(), StringComparison.Ordinal);

        desk.Answers = (_, _, _) => Refused();
        await OnlySuggestedAsync(desk, true);
        var text = await desk.TextAsync();
        Assert.Contains("Sunucu yanıt vermedi.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ürün yok", text, StringComparison.Ordinal);
    }
}
