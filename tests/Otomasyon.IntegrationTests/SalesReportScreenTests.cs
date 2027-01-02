using Microsoft.AspNetCore.Components;
using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Sales;
using Otomasyon.Web.Ui.Reports;

namespace Otomasyon.IntegrationTests;

/// <summary>Müşteri × Ürün, Ürün × Müşteri and Eşdeğer Grup Satışı (T2-11) as they are used; their clients answer from <see cref="ReportDesk"/>.</summary>
public sealed class SalesReportScreenTests
{
    private const string ByCustomer = "GetSalesAsync(False)";
    private const string ByProduct = "GetSalesAsync(True)";

    private static readonly DateOnly Today = IstanbulTime.DayOf(DateTimeOffset.UtcNow);
    private static readonly Guid Bearing = Guid.NewGuid();
    private static readonly string[] Seller = [InventoryPermissions.MovementsView, InventoryPermissions.MovementsExport, InventoryPermissions.PriceView];

    private static SaleRow Row(string customer, string designation, decimal quantity = 10, Guid? party = null, Guid? product = null, bool active = true) =>
        new(party ?? Guid.NewGuid(), "C-" + customer[..1], customer, active, product ?? Guid.NewGuid(), "RLM-" + designation, designation, "SKF", active, "Adet", quantity, 2,
            new DateTimeOffset(2026, 1, 31, 22, 30, 0, TimeSpan.Zero))
        {
            Amounts = [new("TRY", 1500), new("USD", 10)],
            UnpricedLines = 3,
        };

    private static SaleTotals Totals(params ReportUnitQuantity[] quantities) => new(quantities) { Amounts = [new("TRY", 2500.5m)], UnpricedLines = 7 };

    private static Task<object> List(int total, params SaleRow[] rows) =>
        Task.FromResult<object>(ApiResult<SaleList>.Success(new(rows, total, total == 0 ? new([]) : Totals(new("Adet", 12), new("Metre", 3.5m)))));

    private static Task<object> Groups(params SaleGroupRow[] rows) => GroupPage(rows.Length, rows);

    private static Task<object> GroupPage(int total, params SaleGroupRow[] rows) =>
        Task.FromResult<object>(ApiResult<SaleGroupList>.Success(new(rows, total, rows.Length == 0 ? new([]) : Totals(new ReportUnitQuantity("Adet", 50)))));

    [Fact]
    public async Task Sales_page_defaults_to_90_days_and_writes_filters_to_the_address()
    {
        await using var desk = new ReportDesk("/musteri-urun-satislari", [.. Seller, PartiesPermissions.PartiesView, CatalogPermissions.ProductsView]) { Answers = (_, _, _) => List(0) };
        await desk.OpenAsync<CustomerSalesPage>();
        Assert.Equal((ByCustomer, new SaleReportQuery(From: Today.AddDays(-89), To: Today), 0), desk.Asked.Single());

        await desk.PickBranchAsync(ReportDesk.Store);
        await desk.PickDayAsync("Başlangıç", new DateTime(2026, 1, 5));
        await desk.Screen.RunAsync(() => desk.Screen.Parts<ReportBrand>().Single().ValueChanged.InvokeAsync(ReportDesk.Skf.Id));
        await desk.Screen.RunAsync(() => desk.Screen.Parts<PartyPicker>().Single().ValueChanged.InvokeAsync(ReportTexts.Listed(ReportDesk.Ayse)));
        var filters = new SaleReportQuery(ReportDesk.Store.Id, new DateOnly(2026, 1, 5), Today, ReportDesk.Ayse.Id, BrandId: ReportDesk.Skf.Id);
        Assert.Equal(filters, desk.Last<SaleReportQuery>());
        Assert.Equal(ReportTexts.SaleAddress(ReportTexts.SalesByCustomerPath, filters), desk.Address);

        // The file is asked for with the same filters.
        var export = desk.Screen.Parts<ExcelExportButton>().Single();
        Assert.Equal(("musteri-urun-satislari", InventoryPermissions.MovementsExport, filters.Filters()), (export.Key, export.Permission, export.Query!()));

        // A reload, or the browser's way back to this address, is the same list, the customer's name in its box.
        await using var again = new ReportDesk(desk.Address, [.. Seller, PartiesPermissions.PartiesView, CatalogPermissions.ProductsView]) { Answers = (_, _, _) => List(0) };
        await again.OpenAsync<CustomerSalesPage>();
        Assert.Equal(filters, Assert.Single(again.Asked).Query);
        Assert.Equal("Ayşe Makina", again.Screen.Parts<PartyPicker>().Single().Value!.Title);
    }

    /// <summary>Both days taken out is all time, also after a reload; it is not the address without filters, which opens with 90 days.</summary>
    [Fact]
    public async Task Cleared_days_stay_cleared()
    {
        await using var desk = new ReportDesk("/urun-musteri-satislari", Seller) { Answers = (_, _, _) => List(0), Remembered = ReportDesk.Depot.Id.ToString() };
        await desk.OpenAsync<ProductSalesPage>();
        Assert.Equal((ByProduct, ReportDesk.Depot.Id), (desk.Asked[0].Name, desk.Last<SaleReportQuery>().BranchId));
        await desk.PickBranchAsync(null);
        await desk.PickDayAsync("Başlangıç", null);
        await desk.PickDayAsync("Bitiş", null);
        Assert.Equal(new SaleReportQuery(), desk.Last<SaleReportQuery>());

        await using var again = new ReportDesk(desk.Address, Seller) { Answers = (_, _, _) => List(0), Remembered = ReportDesk.Depot.Id.ToString() };
        await again.OpenAsync<ProductSalesPage>();
        Assert.Equal(new SaleReportQuery(), Assert.Single(again.Asked).Query);
    }

    /// <summary>A location remembered on this browser, or named by a link, that the user does not see is not asked for.</summary>
    [Fact]
    public async Task A_location_the_user_does_not_see_is_not_asked_for()
    {
        await using var remembered = new ReportDesk("/esdeger-satislari", Seller) { Answers = (_, _, _) => Groups(), Remembered = Guid.NewGuid().ToString() };
        await remembered.OpenAsync<SaleGroupsPage>();
        await using var linked = new ReportDesk($"/musteri-urun-satislari?lokasyon={Guid.NewGuid()}", Seller) { Answers = (_, _, _) => List(0) };
        await linked.OpenAsync<CustomerSalesPage>();
        Assert.All([remembered, linked], desk => Assert.Null(Assert.IsType<SaleReportQuery>(desk.Asked.Single().Query).BranchId));
    }

    /// <summary>A last day before the first, or a day nobody can read, is said at the boxes; neither the list nor the file is asked for without it.</summary>
    [Fact]
    public async Task Days_that_cannot_be_used_are_said_at_their_boxes()
    {
        await using var desk = new ReportDesk("/musteri-urun-satislari", Seller) { Answers = (_, _, _) => List(1, Row("Ayşe", "6004")) };
        await desk.OpenAsync<CustomerSalesPage>();
        var address = desk.Address;
        await desk.PickDayAsync("Bitiş", new DateTime(2020, 1, 1));
        var text = await desk.TextAsync();
        Assert.Contains("Bitiş tarihi başlangıçtan önce olamaz.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Bu dönemde satış yok.", text, StringComparison.Ordinal);
        Assert.Equal((1, address), (desk.Asked.Count, desk.Address));

        await desk.PickDayAsync("Bitiş", Today.ToDateTime(TimeOnly.MinValue));
        Assert.Equal(2, desk.Asked.Count);
        Assert.DoesNotContain("önce olamaz", await desk.TextAsync(), StringComparison.Ordinal);

        // The first text takes the day away, the second changes no day at all.
        var export = desk.Screen.Service<UnreadNumbers>();
        foreach (var typed in new[] { "32.13.2026", "yarın" })
        {
            await desk.Screen.TypeAsync("Bitiş", typed);
            Assert.Contains("Tarih okunamadı", await desk.TextAsync(), StringComparison.Ordinal);
            Assert.Equal((2, true), (desk.Asked.Count, export.Any(null)));
        }

        await desk.Screen.TypeAsync("Bitiş", "");
        Assert.Equal((3, false), (desk.Asked.Count, export.Any(null)));
        Assert.Equal(new SaleReportQuery(From: Today.AddDays(-89)), desk.Last<SaleReportQuery>());
        Assert.DoesNotContain("Tarih okunamadı", await desk.TextAsync(), StringComparison.Ordinal);
    }

    /// <summary>Two of them side by side on a phone, or a sixth of a computer's page, cut the last digit of the year.</summary>
    [Fact]
    public async Task Each_day_has_room_for_its_year()
    {
        await using var screen = ComponentRenderer.Create();
        await screen.ShowAsync<ReportPeriod>([]);
        Assert.Equal([(12, 4, 0, 3), (12, 4, 0, 3)], screen.Parts<MudItem>().Select(i => (i.xs, i.sm, i.md, i.lg)));
    }

    /// <summary>The box that is wrong says it, in Turkish: the unreadable one, and of two days the wrong way round the last.</summary>
    [Fact]
    public async Task The_box_of_the_wrong_day_is_marked()
    {
        await using var desk = new ReportDesk("/musteri-urun-satislari", Seller) { Answers = (_, _, _) => List(0) };
        await desk.OpenAsync<CustomerSalesPage>();
        Assert.Equal((false, false), await MarkedAsync());
        await desk.Screen.TypeAsync("Başlangıç", "yarın");
        Assert.Equal((true, false), await MarkedAsync());
        await desk.Screen.TypeAsync("Başlangıç", "01.01.2026");
        Assert.Equal((false, false), await MarkedAsync());
        await desk.Screen.TypeAsync("Bitiş", "yarın");
        Assert.Equal((false, true), await MarkedAsync());
        Assert.DoesNotContain("Not a valid", await desk.TextAsync(), StringComparison.Ordinal);
        await desk.Screen.TypeAsync("Bitiş", "31.12.2025");
        Assert.Equal((false, true), await MarkedAsync(ReportPeriod.BackwardsMessage));
        await desk.Screen.TypeAsync("Bitiş", "02.01.2026");
        Assert.Equal((false, false), await MarkedAsync(ReportPeriod.BackwardsMessage));

        // The first day moved past the last one, and back.
        await desk.Screen.TypeAsync("Başlangıç", "03.01.2026");
        Assert.Equal((false, true), await MarkedAsync(ReportPeriod.BackwardsMessage));
        await desk.Screen.TypeAsync("Başlangıç", "02.01.2026");
        Assert.Equal((false, false), await MarkedAsync(ReportPeriod.BackwardsMessage));

        // A day the wrong way round put in the place of a text, then mended from the other box.
        await desk.Screen.TypeAsync("Bitiş", "yarın");
        await desk.Screen.TypeAsync("Bitiş", "01.01.2026");
        Assert.Equal((false, true), await MarkedAsync(ReportPeriod.BackwardsMessage));
        await desk.Screen.TypeAsync("Başlangıç", "01.01.2026");
        Assert.DoesNotContain("aria-invalid=\"true\"", await desk.HtmlAsync(), StringComparison.Ordinal);

        // Taken from the calendar.
        await desk.PickDayAsync("Başlangıç", new DateTime(2026, 1, 4));
        Assert.Equal((false, true), await MarkedAsync(ReportPeriod.BackwardsMessage));

        async Task<(bool First, bool Last)> MarkedAsync(string sentence = ReportPeriod.UnreadableMessage) =>
            (await desk.SaysWrongAsync("Başlangıç", sentence), await desk.SaysWrongAsync("Bitiş", sentence));
    }

    [Fact]
    public async Task Amount_columns_show_only_with_price_view()
    {
        var group = new SaleGroupRow("K:1", "6004", SaleGroupKind.Key, "Adet", 50, 4, [new(Bearing, "RLM-1", "6004", "SKF", true, 50)]);
        foreach (var priced in new[] { true, false })
        {
            string[] rights = priced ? Seller : [InventoryPermissions.MovementsView];
            await using var pairs = new ReportDesk("/musteri-urun-satislari", rights)
            {
                Answers = (_, _, _) => priced ? List(1, Row("Ayşe", "6004"))
                    : Task.FromResult<object>(ApiResult<SaleList>.Success(new([Row("Ayşe", "6004") with { Amounts = null, UnpricedLines = null }], 1, new([new("Adet", 12)])))),
            };
            await pairs.OpenAsync<CustomerSalesPage>();
            await using var groups = new ReportDesk("/esdeger-satislari", rights)
            {
                Answers = (_, _, _) => priced ? Groups(group with { Amounts = [], UnpricedLines = 4 })
                    : Task.FromResult<object>(ApiResult<SaleGroupList>.Success(new([group], 1, new([new("Adet", 12)])))),
            };
            await groups.OpenAsync<SaleGroupsPage>();

            foreach (var said in new[] { await pairs.TextAsync(), await groups.TextAsync() })
            {
                Assert.Equal(priced, said.Contains("Tutar", StringComparison.Ordinal));
                Assert.Equal(priced, said.Contains("Fiyatsız satır", StringComparison.Ordinal));
            }

            Assert.Contains("Toplam: 12 Adet", await pairs.TextAsync(), StringComparison.Ordinal);

            if (priced)
            {
                var text = await pairs.TextAsync();
                Assert.Contains("1.500,00 TRY · 10,00 USD", text, StringComparison.Ordinal);
                Assert.Contains("Toplam: 12 Adet · 3,5 Metre — Tutar: 2.500,50 TRY — Fiyatsız satır: 7", text, StringComparison.Ordinal);
                Assert.Contains("50 Adet 4 — 4", await groups.TextAsync(), StringComparison.Ordinal); // sold, but nothing with a price
            }
        }
    }

    /// <summary>"Nothing has a price" is said by the count of the lines without one, not by a dash between dashes.</summary>
    [Fact]
    public async Task The_totals_leave_the_amount_out_when_nothing_is_priced()
    {
        await using var desk = new ReportDesk("/musteri-urun-satislari", Seller)
        {
            Answers = (_, _, _) => Task.FromResult<object>(ApiResult<SaleList>.Success(new([Row("Ayşe", "6004")], 1, new([new("Adet", 1)]) { Amounts = [], UnpricedLines = 3 }))),
        };
        await desk.OpenAsync<CustomerSalesPage>();
        Assert.Contains("Toplam: 1 Adet — Fiyatsız satır: 3", await desk.TextAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task By_product_swaps_the_first_columns()
    {
        var (ayse, card) = (Guid.NewGuid(), Guid.NewGuid());
        SaleRow[] rows = [Row("Ayşe Makina", "6004", party: ayse, product: card), Row("Ayşe Makina", "6205", party: ayse), Row("Berk Rulman", "6004", product: card, active: false)];
        foreach (var byProduct in new[] { false, true })
        {
            SaleRow[] sorted = byProduct ? [rows[0], rows[2], rows[1]] : rows;
            await using var desk = new ReportDesk(byProduct ? "/urun-musteri-satislari" : "/musteri-urun-satislari", Seller)
            {
                Answers = (_, _, _) => List(3, sorted), Remembered = ReportDesk.Store.Id.ToString(),
            };
            await (byProduct ? desk.OpenAsync<ProductSalesPage>() : desk.OpenAsync<CustomerSalesPage>());
            Assert.Equal(byProduct ? ByProduct : ByCustomer, desk.Asked.Single().Name);
            var text = await desk.TextAsync();
            Assert.Contains(byProduct ? "Ürün × Müşteri Satışı" : "Müşteri × Ürün Satışı", text, StringComparison.Ordinal);
            Assert.Contains(byProduct ? " Ürün Müşteri Miktar Satış sayısı Son satış " : " Müşteri Ürün Miktar Satış sayısı Son satış ", text, StringComparison.Ordinal);
            Assert.Contains("10 Adet 2 01.02.2026", text, StringComparison.Ordinal); // half past one at night in Istanbul
            Assert.Equal(2, text.Split("(pasif)").Length - 1);

            // The name of the row above stands there once in the table; a phone's cards each say it.
            var html = await desk.HtmlAsync();
            Assert.Equal(1, html.Split("repeated-name").Length - 1);

            // A row opens the movements behind it at the same location, by a click and by the link of its second name, whose click the row does not hear too.
            var behind = ReportTexts.MovementAddress(new MovementQuery(ReportDesk.Store.Id, Today.AddDays(-89), Today, card, PartyId: ayse));
            Assert.True(desk.Screen.LinksKeepTheirTaps(behind));
            await desk.ClickRowAsync(rows[0]);
            Assert.Equal(behind, desk.Address);
        }
    }

    /// <summary>Hareket Geçmişi cannot be asked for "without a customer": such a row opens nothing instead of every customer's movements.</summary>
    [Fact]
    public async Task A_row_without_a_customer_opens_nothing()
    {
        var row = Row("Müşterisiz", "6004") with { PartyId = null, PartyCode = null };
        foreach (var byProduct in new[] { false, true })
        {
            var address = byProduct ? "/urun-musteri-satislari" : "/musteri-urun-satislari";
            await using var desk = new ReportDesk(address, Seller) { Answers = (_, _, _) => List(1, row) };
            await (byProduct ? desk.OpenAsync<ProductSalesPage>() : desk.OpenAsync<CustomerSalesPage>());
            Assert.Contains("Müşterisiz", await desk.TextAsync(), StringComparison.Ordinal);
            var html = await desk.HtmlAsync();
            Assert.DoesNotContain("href=\"/hareketler", html, StringComparison.Ordinal);
            Assert.DoesNotContain("search-stock", html, StringComparison.Ordinal);
            await desk.ClickRowAsync(row);
            Assert.Equal(address, desk.Address);
        }
    }

    /// <summary>A chosen card is read with the right to see the stock; without both rights the box could only refuse.</summary>
    [Theory]
    [InlineData(false, CatalogPermissions.ProductsView)]
    [InlineData(false, InventoryPermissions.StockView)]
    [InlineData(true, CatalogPermissions.ProductsView, InventoryPermissions.StockView)]
    public async Task The_product_box_needs_the_rights_to_the_card_and_to_its_stock(bool offered, params string[] rights)
    {
        await using var desk = new ReportDesk("/musteri-urun-satislari", [.. Seller, .. rights]) { Answers = (_, _, _) => List(0) };
        await desk.OpenAsync<CustomerSalesPage>();
        Assert.Equal(offered, desk.Screen.Parts<ProductPicker>().Count == 1);
        Assert.Equal(rights.Contains(CatalogPermissions.ProductsView), desk.Screen.Parts<ReportBrand>().Count == 1);
    }

    [Fact]
    public async Task Group_row_lists_brands_and_links_to_customers()
    {
        SaleGroupMember[] members =
            [new(Bearing, "RLM-1", "6004 2RS", "SKF", true, 30), new(Guid.NewGuid(), "RLM-2", "6004-2RSR", "FAG", false, 12)];
        await using var desk = new ReportDesk($"/esdeger-satislari?lokasyon={ReportDesk.Store.Id}&baslangic=2026-01-01&bitis=2026-02-28", Seller)
        {
            Answers = (_, _, _) => Groups(
                new("K:6004", "6004 · MUHUR-2", SaleGroupKind.Key, "Adet", 42, 4, members), new("G:gres", "Gres EP2", SaleGroupKind.Group, "Kg", 12, 1, members[..1]),
                new("G:gres", "Gres EP2", SaleGroupKind.Group, "Adet", 5, 1, members[1..])),
        };
        await desk.OpenAsync<SaleGroupsPage>();
        var (html, text) = (await desk.HtmlAsync(), await desk.TextAsync());
        Assert.Contains("6004 · MUHUR-2 SKF: 30 · FAG: 12 (pasif) 42 Adet", text, StringComparison.Ordinal);
        Assert.Contains("12 Kg", text, StringComparison.Ordinal);
        Assert.Contains("5 Adet", text, StringComparison.Ordinal);

        var customers = ReportTexts.SaleAddress(
            ReportTexts.SalesByProductPath, new SaleReportQuery(ReportDesk.Store.Id, new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 28), ProductId: Bearing));
        Assert.Contains($"href=\"{customers}\"", html, StringComparison.Ordinal);

        // The file is asked for with the same filters.
        var export = desk.Screen.Parts<ExcelExportButton>().Single();
        Assert.Equal(
            ("esdeger-satislari", InventoryPermissions.MovementsExport, new SaleReportQuery(ReportDesk.Store.Id, new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 28)).Filters()),
            (export.Key, export.Permission, export.Query?.Invoke()));

        // Ürün × Müşteri opens with them; a card this user cannot look up is a chip that drops the filter.
        await using var opened = new ReportDesk(customers, Seller) { Answers = (_, _, _) => List(0) };
        await opened.OpenAsync<ProductSalesPage>();
        Assert.Equal(new SaleReportQuery(ReportDesk.Store.Id, new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 28), ProductId: Bearing), opened.Last<SaleReportQuery>());
        await opened.Screen.RunAsync(() => opened.Screen.Parts<MudChip<string>>().Single().OnClose.InvokeAsync());
        Assert.Null(opened.Last<SaleReportQuery>().ProductId);
    }

    /// <summary>The same key under two root categories: each row says which one is its own.</summary>
    [Fact]
    public async Task Groups_of_one_name_are_told_apart_by_their_root_category()
    {
        SaleGroupRow Group(string key, SaleGroupKind kind, string? root) =>
            new(key, "6004 · MUHUR-2", kind, "Adet", 5, 1, [new(Guid.NewGuid(), "RLM-1", "6004 2RS", "SKF", true, 5)]) { RootCategoryName = root };
        await using var desk = new ReportDesk("/esdeger-satislari", Seller)
        {
            Answers = (_, _, _) => Groups(Group("K:1", SaleGroupKind.Key, "Rulman"), Group("K:2", SaleGroupKind.Key, "Kayış"), Group("G:1", SaleGroupKind.Group, null)),
        };
        await desk.OpenAsync<SaleGroupsPage>();
        var text = await desk.TextAsync();
        Assert.Contains("6004 · MUHUR-2 Rulman SKF: 5", text, StringComparison.Ordinal);
        Assert.Contains("6004 · MUHUR-2 Kayış SKF: 5", text, StringComparison.Ordinal);
        Assert.Contains("6004 · MUHUR-2 SKF: 5", text, StringComparison.Ordinal);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(await desk.HtmlAsync(), "<div class=\"mud-text-secondary\">(Rulman|Kayış)</div>"));
    }

    /// <summary>A group whose cards are kept in two units is two rows, also when the second one stands on the next page.</summary>
    [Fact]
    public async Task A_group_in_two_units_keeps_both_rows_over_two_pages()
    {
        SaleGroupRow[] rows = [.. new[] { "Kg", "Adet" }.Select(unit => new SaleGroupRow("G:gres", "Gres EP2", SaleGroupKind.Group, unit, 5, 1, []))];
        await using var desk = new ReportDesk("/esdeger-satislari", Seller) { Answers = (_, _, skip) => skip == 0 ? GroupPage(2, rows[0]) : GroupPage(2, rows) };
        await desk.OpenAsync<SaleGroupsPage>();
        await desk.Screen.ClickAsync("Daha fazla göster (1 / 2)");
        Assert.Equal(["Kg", "Adet"], desk.Screen.Parts<MudTable<SaleGroupRow>>().Single().Items!.Select(r => r.BaseUnit));
    }

    /// <summary>
    /// The boxes are switched off until the page knows its filters: used before that, they would write an address of their own, and the
    /// 90 days and the remembered location would be lost. A choice that comes in all the same (typed before a menu click) is left out.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_boxes_wait_until_the_page_knows_its_filters(bool lookups)
    {
        var waits = new TaskCompletionSource();
        await using var desk = new ReportDesk("/esdeger-satislari", [.. Seller, CatalogPermissions.ProductsView])
        {
            Answers = (_, _, _) => Groups(), Remembered = ReportDesk.Depot.Id.ToString(), Lookups = lookups ? waits.Task : Task.CompletedTask, Browser = lookups ? Task.CompletedTask : waits.Task,
        };
        var opened = await desk.BeginAsync<SaleGroupsPage>();
        Assert.Equal((0, 5), await desk.BoxesAsync());
        await desk.PickDayAsync("Başlangıç", new DateTime(2026, 1, 5));
        await desk.Screen.RunAsync(() => desk.Screen.Parts<MudTextField<string>>().Single(b => b.Label == "İç kod ya da tam kod içinde").ValueChanged.InvokeAsync("6004-ZZ"));
        Assert.Equal((0, "/esdeger-satislari"), (desk.Asked.Count, desk.Address));

        waits.SetResult();
        await opened();
        Assert.Equal(new SaleReportQuery(ReportDesk.Depot.Id, Today.AddDays(-89), Today), Assert.Single(desk.Asked).Query);
        Assert.Equal((5, 0), await desk.BoxesAsync());
        Assert.DoesNotContain("6004-ZZ", await desk.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>Pressed before the page knows its filters, "Excel'e aktar" would make a file without the 90 days and the remembered location.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_Excel_button_waits_until_the_page_knows_its_filters(bool lookups)
    {
        await WaitsAsync<CustomerSalesPage>("/musteri-urun-satislari", List(0));
        await WaitsAsync<ProductSalesPage>("/urun-musteri-satislari", List(0));
        await WaitsAsync<SaleGroupsPage>("/esdeger-satislari", Groups());

        async Task WaitsAsync<TPage>(string address, Task<object> answer)
            where TPage : IComponent
        {
            var (waits, late) = (new TaskCompletionSource(), new TaskCompletionSource<object>());
            await using var desk = new ReportDesk(address, Seller)
            {
                Answers = (_, _, _) => late.Task, Remembered = ReportDesk.Depot.Id.ToString(), Lookups = lookups ? waits.Task : Task.CompletedTask, Browser = lookups ? Task.CompletedTask : waits.Task,
            };
            var opened = await desk.BeginAsync<TPage>();
            Assert.True(desk.ExportIsOff());

            // With the filters it is on: the file does not wait for the list on the screen.
            waits.SetResult();
            await desk.UntilAsync(() => desk.Asked.Count == 1);
            Assert.False(desk.ExportIsOff());
            late.SetResult(await answer);
            await opened();
        }
    }

    /// <summary>A card is read before the page is told of it; the user may have gone on to another page by then.</summary>
    [Fact]
    public async Task A_choice_that_comes_in_after_the_page_was_left_does_not_bring_it_back()
    {
        await using var desk = new ReportDesk("/musteri-urun-satislari", [.. Seller, CatalogPermissions.ProductsView, InventoryPermissions.StockView]) { Answers = (_, _, _) => List(0) };
        await desk.OpenAsync<CustomerSalesPage>();
        var chosen = desk.Screen.Parts<ProductPicker>().Single().ValueChanged;
        await desk.Screen.LeaveAsync<CustomerSalesPage>();
        await desk.GoAsync("/stok-durumu");
        await desk.Screen.RunAsync(() => chosen.InvokeAsync(null));
        Assert.Equal((1, "/stok-durumu"), (desk.Asked.Count, desk.Address));
    }

    /// <summary>While the first list is read the boxes already show what it was asked with, and a change of one keeps the others.</summary>
    [Fact]
    public async Task The_filters_are_shown_while_the_first_list_loads()
    {
        var (lookups, late) = (new TaskCompletionSource(), new TaskCompletionSource<object>());
        await using var desk = new ReportDesk("/musteri-urun-satislari", Seller) { Answers = (_, _, _) => late.Task, Remembered = ReportDesk.Depot.Id.ToString(), Lookups = lookups.Task };
        var opened = await desk.BeginAsync<CustomerSalesPage>();
        lookups.SetResult();
        await desk.UntilAsync(() => desk.Asked.Count == 1);
        var (location, period) = (desk.Screen.Parts<ReportLocation>().Single(), desk.Screen.Parts<ReportPeriod>().Single());
        Assert.Equal((ReportDesk.Depot.Id, 2, Today.AddDays(-89), Today), (location.Value, location.Branches.Count, period.From, period.To));
        Assert.True(desk.Screen.Parts<MudTable<SaleRow>>().Single().Loading);

        desk.Answers = (_, _, _) => List(0);
        await desk.PickDayAsync("Başlangıç", new DateTime(2026, 5, 1));
        Assert.Equal(new SaleReportQuery(ReportDesk.Depot.Id, new DateOnly(2026, 5, 1), Today), desk.Last<SaleReportQuery>());
        late.SetResult(ApiResult<SaleList>.Success(new([], 0, new([]))));
        await opened();
    }

    /// <summary>Nor do the other boxes wait for the name of a customer the address asks for.</summary>
    [Fact]
    public async Task The_filters_are_shown_while_a_name_is_read()
    {
        var name = new TaskCompletionSource();
        await using var desk = new ReportDesk("/musteri-urun-satislari", [.. Seller, PartiesPermissions.PartiesView]) { Answers = (_, _, _) => List(1, Row("Ayşe", "6004")) };
        await desk.OpenAsync<CustomerSalesPage>();
        desk.Names = name.Task;
        await desk.GoAsync($"/musteri-urun-satislari?lokasyon={ReportDesk.Store.Id}&bitis=2026-02-28&cari={ReportDesk.Ayse.Id}");
        Assert.Equal((ReportDesk.Store.Id, new DateOnly(2026, 2, 28)), (desk.Screen.Parts<ReportLocation>().Single().Value, desk.Screen.Parts<ReportPeriod>().Single().To));
        Assert.True(desk.Screen.Parts<MudTable<SaleRow>>().Single().Loading);
        Assert.Single(desk.Asked);
        name.SetResult();
        await desk.UntilAsync(() => desk.Screen.Parts<PartyPicker>().Single().Value?.Title == "Ayşe Makina");
        Assert.Equal(new SaleReportQuery(ReportDesk.Store.Id, To: new DateOnly(2026, 2, 28), PartyId: ReportDesk.Ayse.Id), desk.Last<SaleReportQuery>());
    }

    /// <summary>The menu's click over a filtered list, or another location: the old rows are gone at once and the table says that it loads.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_old_list_is_gone_while_the_new_one_loads(bool menu)
    {
        var (late, remembers) = (new TaskCompletionSource<object>(), new TaskCompletionSource());
        await using var desk = new ReportDesk($"/musteri-urun-satislari?lokasyon={ReportDesk.Store.Id}", Seller) { Answers = (_, _, _) => List(1, Row("Ayşe", "6004")) };
        await desk.OpenAsync<CustomerSalesPage>();
        Assert.Contains("6004", await desk.TextAsync(), StringComparison.Ordinal);

        (desk.Answers, desk.Browser) = ((_, _, _) => late.Task, remembers.Task);
        var going = menu ? desk.GoAsync("/musteri-urun-satislari") : desk.PickBranchAsync(ReportDesk.Depot);

        // Also while the browser is still asked for its location; the one that was chosen it may keep when it likes.
        await LoadsAsync();
        Assert.Equal(menu ? 1 : 2, desk.Asked.Count);
        remembers.SetResult();
        await desk.UntilAsync(() => desk.Asked.Count == 2);
        await LoadsAsync();
        Assert.Equal(menu ? Today : null, desk.Screen.Parts<ReportPeriod>().Single().To);
        late.SetResult(ApiResult<SaleList>.Success(new([Row("Berk", "6205")], 1, new([]))));
        await going;
        await desk.UntilAsync(() => !desk.Screen.Parts<MudTable<SaleRow>>().Single().Loading);
        Assert.Contains("6205", await desk.TextAsync(), StringComparison.Ordinal);

        async Task LoadsAsync()
        {
            Assert.True(desk.Screen.Parts<MudTable<SaleRow>>().Single().Loading);
            Assert.DoesNotContain("6004", await desk.TextAsync(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Empty_and_error_states()
    {
        foreach (var fails in new[] { false, true })
        {
            await using var pairs = new ReportDesk("/musteri-urun-satislari", Seller) { Answers = (_, _, _) => fails ? Refused<SaleList>() : List(0) };
            await pairs.OpenAsync<CustomerSalesPage>();
            await using var groups = new ReportDesk("/esdeger-satislari", Seller) { Answers = (_, _, _) => fails ? Refused<SaleGroupList>() : Groups() };
            await groups.OpenAsync<SaleGroupsPage>();
            foreach (var text in new[] { await pairs.TextAsync(), await groups.TextAsync() })
            {
                // A list that could not be read is not an empty one.
                Assert.Equal(!fails, text.Contains("Bu dönemde satış yok.", StringComparison.Ordinal));
                Assert.Equal(fails, text.Contains("Bu lokasyonun stoğuna erişiminiz yok.", StringComparison.Ordinal));
                Assert.DoesNotContain("Toplam:", text, StringComparison.Ordinal);
            }
        }

        static Task<object> Refused<T>() => Task.FromResult<object>(ApiResult<T>.Failed(["Bu lokasyonun stoğuna erişiminiz yok."]));
    }

    [Fact]
    public async Task More_button_appends_the_next_page()
    {
        var first = Row("Ayşe", "6004");
        await using var desk = new ReportDesk("/musteri-urun-satislari", Seller);
        desk.Answers = (_, _, skip) => skip == 0 ? List(3, first, Row("Berk", "6205")) : Task.FromResult<object>(ApiResult<SaleList>.Failed(["Bağlantı koptu."]));
        await desk.OpenAsync<CustomerSalesPage>();
        await desk.Screen.ClickAsync("Daha fazla göster (2 / 3)");

        // Why it brought nothing is said, and the list stays.
        var text = await desk.TextAsync();
        Assert.Contains("Bağlantı koptu.", text, StringComparison.Ordinal);
        Assert.Contains("6205", text, StringComparison.Ordinal);

        // A sale made meanwhile moved a row to the next page: it is not shown twice.
        desk.Answers = (_, _, _) => List(3, desk.Screen.Parts<MudTable<SaleRow>>().Single().Items!.Last() with { }, Row("Cem", "6306"));
        await desk.Screen.ClickAsync("Daha fazla göster (2 / 3)");
        Assert.Equal([0, 2, 2], desk.Asked.Select(a => a.Skip));
        text = await desk.TextAsync();
        Assert.DoesNotContain("Bağlantı koptu.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Daha fazla göster", text, StringComparison.Ordinal);
        Assert.Equal(["6004", "6205", "6306"], desk.Screen.Parts<MudTable<SaleRow>>().Single().Items!.Select(r => r.Designation));
    }

    /// <summary>An answer overtaken by another filter is dropped, the first page's and a further one's.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_late_answer_does_not_replace_a_newer_list(bool more)
    {
        var late = new TaskCompletionSource<object>();
        await using var desk = new ReportDesk("/musteri-urun-satislari", Seller) { Answers = (_, _, _) => List(2, Row("Ayşe", "6004")) };
        await desk.OpenAsync<CustomerSalesPage>();
        desk.Answers = (_, _, _) => late.Task;
        var older = more ? desk.Screen.ClickAsync("Daha fazla göster (1 / 2)") : desk.PickBranchAsync(ReportDesk.Store);
        await desk.UntilAsync(() => desk.Asked.Count == 2);
        desk.Answers = (_, _, _) => List(1, Row("Berk", "6205"));
        await desk.PickBranchAsync(ReportDesk.Depot);
        late.SetResult(ApiResult<SaleList>.Success(new([Row("Cem", "6306")], 2, new([]))));
        await older;
        Assert.Equal(["6205"], desk.Screen.Parts<MudTable<SaleRow>>().Single().Items!.Select(r => r.Designation));
        Assert.Contains("1 satır", await desk.TextAsync(), StringComparison.Ordinal);
    }

    /// <summary>The menu opens the page anew over a filtered list, and the browser's back brings that list again.</summary>
    [Fact]
    public async Task The_menu_and_the_way_back_are_followed()
    {
        await using var desk = new ReportDesk("/esdeger-satislari", Seller) { Answers = (_, _, _) => Groups() };
        await desk.OpenAsync<SaleGroupsPage>();
        await desk.Screen.KeyAsync("İç kod ya da tam kod içinde", "60 04");
        await desk.UntilAsync(() => desk.Asked.Count == 2);
        Assert.Equal("60 04", desk.Last<SaleReportQuery>().Text);
        var filtered = desk.Address;

        await desk.GoAsync("/esdeger-satislari");
        Assert.Equal(new SaleReportQuery(From: Today.AddDays(-89), To: Today), desk.Last<SaleReportQuery>());
        await desk.GoAsync(filtered);
        Assert.Equal((4, "60 04"), (desk.Asked.Count, desk.Last<SaleReportQuery>().Text));
    }

    [Fact]
    public async Task Locations_that_could_not_be_read_are_said()
    {
        await using var desk = new ReportDesk("/musteri-urun-satislari", Seller) { Answers = (_, _, _) => List(0), BranchFailure = "Sunucuya ulaşılamadı." };
        await desk.OpenAsync<CustomerSalesPage>();
        Assert.Contains("Lokasyonlar okunamadı, seçilemiyor: Sunucuya ulaşılamadı.", await desk.TextAsync(), StringComparison.Ordinal);
    }
}
