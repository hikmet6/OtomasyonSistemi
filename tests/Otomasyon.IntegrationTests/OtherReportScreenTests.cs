using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Pages.Operations;
using Otomasyon.Web.Ui.Pages.Stock;
using Otomasyon.Web.Ui.Reports;

namespace Otomasyon.IntegrationTests;

/// <summary>Hareketsiz Stok, Açık / Eski Muhafazalı and Süresi Dolan Ayırmalar (T2-11) as they are used; their clients answer from <see cref="ReportDesk"/>.</summary>
public sealed class OtherReportScreenTests
{
    private static readonly DateOnly Today = IstanbulTime.DayOf(DateTimeOffset.UtcNow);

    private static readonly Guid Bearing = Guid.NewGuid();

    private static IdleStockRow Idle(string designation, DateTimeOffset? last = null) =>
        new(Guid.NewGuid(), "RLM-" + designation, designation, "SKF", false, "Adet", 8, [new("DEPO", 5), new("MAGAZA", 3)], new DateOnly(2026, 2, 1), last, 332);

    private static Task<object> IdleList(int total, DateOnly? since, bool all, params IdleStockRow[] rows) =>
        Task.FromResult<object>(ApiResult<IdleStockList>.Success(new(rows, total, since, all)));

    private static Task<object> Opened(params OpenPackagingRow[] rows) =>
        Task.FromResult<object>(ApiResult<OpenPackagingList>.Success(new(rows, rows.Length)));

    private static Task<object> Expired(params ExpiredReservationRow[] rows) => ExpiredPage(rows.Length, rows);

    private static Task<object> ExpiredPage(int total, params ExpiredReservationRow[] rows) =>
        Task.FromResult<object>(ApiResult<ExpiredReservationList>.Success(new(rows, total)));

    /// <summary>What the Excel button asks for: the file's key, its permission and the filters of the list.</summary>
    private static (string Key, string Permission, string? Filters) Export(ReportDesk desk) =>
        desk.Screen.Parts<ExcelExportButton>().Single() is var button ? (button.Key, button.Permission, button.Query?.Invoke()) : default;

    [Fact]
    public async Task Idle_page_warns_when_history_is_shorter_than_the_period()
    {
        const string Unseen = "Satışlar yalnız erişebildiğiniz lokasyonlardan sayılır.";
        var since = Today.AddDays(-100);
        var warning = $"Stok hareketleri {since:dd.MM.yyyy} tarihinden beri kayıtlı; seçtiğiniz süreden kısa.";
        await using var desk = new ReportDesk("/hareketsiz-stok", InventoryPermissions.StockView, InventoryPermissions.StockExport) { Answers = (_, _, _) => IdleList(1, since, all: false, Idle("6004")) };
        await desk.OpenAsync<IdleStockPage>();
        Assert.Equal(new IdleStockQuery(Days: 180), desk.Last<IdleStockQuery>());
        var text = await desk.TextAsync();
        Assert.Contains(warning, text, StringComparison.Ordinal);
        Assert.Contains(Unseen, text, StringComparison.Ordinal);

        desk.Answers = (_, _, _) => IdleList(1, since, all: true, Idle("6004"));
        await ChipAsync(desk, 90);
        text = await desk.TextAsync();
        Assert.Equal(90, desk.Last<IdleStockQuery>().Days);
        Assert.DoesNotContain(warning, text, StringComparison.Ordinal);
        Assert.DoesNotContain(Unseen, text, StringComparison.Ordinal);

        // On the hundredth day itself the records are long enough.
        await desk.Screen.TypeAsync("Gün", "100");
        Assert.DoesNotContain("tarihinden beri kayıtlı", await desk.TextAsync(), StringComparison.Ordinal);
        await desk.Screen.TypeAsync("Gün", "101");
        Assert.Contains(warning, await desk.TextAsync(), StringComparison.Ordinal);
        Assert.Contains("gun=101", desk.Address, StringComparison.Ordinal);
        Assert.Equal(("hareketsiz-stok", InventoryPermissions.StockExport, "days=101"), Export(desk));
    }

    /// <summary>A number of days the report cannot use is said and asks nothing, on the screen and in the file; a chip puts it right, an emptied box is 180.</summary>
    [Fact]
    public async Task Days_that_cannot_be_used_are_not_asked_for()
    {
        await using var desk = new ReportDesk("/hareketsiz-stok?gun=365", InventoryPermissions.StockView) { Answers = (_, _, _) => IdleList(0, null, true) };
        await desk.OpenAsync<IdleStockPage>();
        Assert.Equal(365, desk.Last<IdleStockQuery>().Days);
        foreach (var typed in new[] { "0", "3651", "1,5", "abc" })
        {
            await desk.Screen.TypeAsync("Gün", typed);
            var text = await desk.TextAsync();
            Assert.Contains(typed == "abc" ? "süzgeçteki işaretli alanı düzeltin" : "Gün sayısı 1 ile 3650 arasında bir tam sayı olmalı.", text, StringComparison.Ordinal);
            Assert.DoesNotContain("hareketsiz stok yok", text, StringComparison.Ordinal);
            Assert.Equal((1, "/hareketsiz-stok?gun=365"), (desk.Asked.Count, desk.Address));
        }

        await ChipAsync(desk, 90);
        Assert.Equal((2, 90m), (desk.Asked.Count, desk.Last<IdleStockQuery>().Days));
        await desk.Screen.TypeAsync("Gün", "");
        Assert.Null(desk.Last<IdleStockQuery>().Days);
        Assert.Equal("180", desk.Screen.Parts<Otomasyon.Web.Ui.Operations.NumberBox>().Single().Placeholder);
    }

    /// <summary>A box of whole days does not explain how a decimal is written.</summary>
    [Fact]
    public async Task A_box_of_whole_days_asks_for_a_whole_number()
    {
        const string Sentence = "Sayı anlaşılmadı; tam sayı yazın (ör. 30).";
        await using var idle = new ReportDesk("/hareketsiz-stok", InventoryPermissions.StockView) { Answers = (_, _, _) => IdleList(0, null, true) };
        await idle.OpenAsync<IdleStockPage>();
        await idle.Screen.TypeAsync("Gün", "abc");
        Assert.True(await idle.SaysWrongAsync("Gün", Sentence));

        await using var packaging = new ReportDesk("/acik-muhafaza", InventoryPermissions.StockView) { Answers = (_, _, _) => Opened() };
        await packaging.OpenAsync<OpenPackagingPage>();
        await packaging.Screen.TypeAsync("En az kaç gündür stokta", "abc");
        Assert.True(await packaging.SaysWrongAsync("En az kaç gündür stokta", Sentence));
    }

    /// <summary>While the box holds a text nobody can read no chip is the chosen one, so that "180 gün" can be pressed.</summary>
    [Fact]
    public async Task No_chip_is_chosen_while_the_days_cannot_be_read()
    {
        await using var desk = new ReportDesk("/hareketsiz-stok", InventoryPermissions.StockView) { Answers = (_, _, _) => IdleList(0, null, true) };
        await desk.OpenAsync<IdleStockPage>();
        Assert.Equal(["180 gün"], await ChosenAsync());
        await desk.Screen.TypeAsync("Gün", "abc");
        Assert.Empty(await ChosenAsync());

        await ChipAsync(desk, 180);
        Assert.Equal(["180 gün"], await ChosenAsync());
        Assert.Equal((2, 180m), (desk.Asked.Count, desk.Last<IdleStockQuery>().Days));

        async Task<IEnumerable<string>> ChosenAsync() =>
            Regex.Matches(await desk.HtmlAsync(), "class=\"mud-chip ([^\"]*)\".*?([0-9]+ gün)", RegexOptions.Singleline)
                .Where(m => m.Groups[1].Value.Contains("mud-chip-filled", StringComparison.Ordinal)).Select(m => m.Groups[2].Value);
    }

    [Fact]
    public async Task An_idle_row_says_where_it_is_and_opens_the_movements_of_its_card()
    {
        var row = Idle("6004 2RS", new DateTimeOffset(2026, 5, 15, 22, 0, 0, TimeSpan.Zero));
        foreach (var may in new[] { true, false })
        {
            string[] rights = may ? [InventoryPermissions.StockView, InventoryPermissions.MovementsView] : [InventoryPermissions.StockView];
            await using var desk = new ReportDesk($"/hareketsiz-stok?lokasyon={ReportDesk.Depot.Id}", rights) { Answers = (_, _, _) => IdleList(2, null, true, row, Idle("6205")) };
            await desk.OpenAsync<IdleStockPage>();
            Assert.Contains("6004 2RS · SKF RLM-6004 2RS (pasif) 8 Adet DEPO 5 · MAGAZA 3 01.02.2026 16.05.2026 332", await desk.TextAsync(), StringComparison.Ordinal);
            Assert.Contains("01.02.2026 — 332", await desk.TextAsync(), StringComparison.Ordinal);

            // At every location: the last sale may have been at another one. The row does not hear the link's click too.
            var movements = $"/hareketler?urun={row.ProductId}";
            Assert.Equal(may, desk.Screen.LinksKeepTheirTaps(movements));
            Assert.Equal(may, (await desk.HtmlAsync()).Contains($"href=\"{movements}\"", StringComparison.Ordinal));
            await desk.ClickRowAsync(row);
            Assert.Equal(may ? movements : $"/hareketsiz-stok?lokasyon={ReportDesk.Depot.Id}", desk.Address);
        }
    }

    [Fact]
    public async Task Open_packaging_filters_by_the_conditions_it_is_about_and_by_age()
    {
        var opened = new StorageConditionInfo(Guid.NewGuid(), "Açık", 1, false, false, true);
        await using var desk = new ReportDesk("/acik-muhafaza", InventoryPermissions.StockView, InventoryPermissions.StockExport)
        {
            Conditions =
            [
                new(Guid.NewGuid(), "Kutulu", 6, true, false, true), new(Guid.NewGuid(), "Belirtilmemiş", 9, false, true, true),
                new(Guid.NewGuid(), "Poşetli", 3, false, false, false), opened,
            ],
            Answers = (_, _, _) => Opened([.. new[] { "L-7", "L-8", null }.Select(lot => new OpenPackagingRow(
                Bearing, "RLM-1", "6004 2RS", "SKF", true, "DEPO", "AA03", "Açık", new DateOnly(2026, 3, 1), 304, lot, 2, "Adet"))]),
        };
        await desk.OpenAsync<OpenPackagingPage>();
        Assert.Equal(new OpenPackagingQuery(), desk.Last<OpenPackagingQuery>());
        // Rows alike but for their lot say it.
        foreach (var condition in new[] { "Açık · Lot L-7", "Açık · Lot L-8", "Açık" })
        {
            Assert.Contains($"6004 2RS · SKF RLM-1 DEPO AA03 {condition} 01.03.2026 304 2 Adet", await desk.TextAsync(), StringComparison.Ordinal);
        }

        var box = desk.Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Muhafaza");
        await desk.Screen.RunAsync(() => box.ValueChanged.InvokeAsync(opened.Id));
        await desk.Screen.TypeAsync("En az kaç gündür stokta", "365");
        Assert.Equal(new OpenPackagingQuery(ConditionId: opened.Id, MinDays: 365), desk.Last<OpenPackagingQuery>());
        Assert.Equal(ReportTexts.PackagingAddress(new(ConditionId: opened.Id, MinDays: 365)), desk.Address);
        Assert.Equal(("acik-muhafaza", InventoryPermissions.StockExport, new OpenPackagingQuery(ConditionId: opened.Id, MinDays: 365).Filters()), Export(desk));
        await desk.Screen.TypeAsync("En az kaç gündür stokta", "-1");
        Assert.Contains("Gün sayısı 0 ile 3650 arasında bir tam sayı olmalı.", await desk.TextAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Expired_reservation_row_links_to_the_document()
    {
        var order = Guid.NewGuid();
        await using var desk = new ReportDesk($"/suresi-dolan-ayirmalar?cari={ReportDesk.Ayse.Id}", InventoryPermissions.ReservationsView, InventoryPermissions.BinsExport, PartiesPermissions.PartiesView)
        {
            Answers = (_, _, _) => Expired(new ExpiredReservationRow(
                order, "AYR-000004", "DEPO", "Ayşe Makina", new DateOnly(2026, 12, 20), 10, Guid.NewGuid(), "RLM-1", "6004 2RS", "SKF", true, 3, "Adet")),
        };
        await desk.OpenAsync<ExpiredReservationsPage>();
        Assert.Equal(new ExpiredReservationQuery(PartyId: ReportDesk.Ayse.Id), desk.Last<ExpiredReservationQuery>());
        Assert.Contains("AYR-000004 DEPO Ayşe Makina 20.12.2026 10 gün 6004 2RS · SKF RLM-1 3 Adet", await desk.TextAsync(), StringComparison.Ordinal);
        Assert.Contains($"href=\"/siparisler/{order}\"", await desk.HtmlAsync(), StringComparison.Ordinal);
        Assert.Equal(("suresi-dolan-ayirmalar", InventoryPermissions.BinsExport, new ExpiredReservationQuery(PartyId: ReportDesk.Ayse.Id).Filters()), Export(desk));
    }

    /// <summary>A reservation of two cards is two rows, also when the second one stands on the next page.</summary>
    [Fact]
    public async Task A_reservation_of_two_cards_keeps_both_rows_over_two_pages()
    {
        var order = Guid.NewGuid();
        ExpiredReservationRow[] rows = [.. new[] { "6004", "6205" }.Select(card => new ExpiredReservationRow(
            order, "AYR-000004", "DEPO", "Ayşe Makina", new DateOnly(2026, 12, 20), 10, Guid.NewGuid(), "RLM-" + card, card, "SKF", true, 3, "Adet"))];
        await using var desk = new ReportDesk("/suresi-dolan-ayirmalar", InventoryPermissions.ReservationsView) { Answers = (_, _, skip) => skip == 0 ? ExpiredPage(2, rows[0]) : ExpiredPage(2, rows) };
        await desk.OpenAsync<ExpiredReservationsPage>();
        await desk.Screen.ClickAsync("Daha fazla göster (1 / 2)");
        Assert.Equal(["6004", "6205"], desk.Screen.Parts<MudTable<ExpiredReservationRow>>().Single().Items!.Select(r => r.Designation));
    }

    /// <summary>On every one of these pages the boxes, the chips and the Excel button are switched off until the page knows its filters (see the sales pages).</summary>
    [Fact]
    public async Task The_boxes_wait_until_the_page_knows_its_filters()
    {
        await WaitsAsync<IdleStockPage>("/hareketsiz-stok", 5, IdleList(0, null, true));
        await WaitsAsync<OpenPackagingPage>("/acik-muhafaza", 6, Opened());
        await WaitsAsync<ExpiredReservationsPage>("/suresi-dolan-ayirmalar", 2, Expired());

        static async Task WaitsAsync<TPage>(string address, int boxes, Task<object> answer)
            where TPage : IComponent
        {
            var waits = new TaskCompletionSource();
            string[] rights = [InventoryPermissions.StockView, InventoryPermissions.StockExport, InventoryPermissions.ReservationsView, InventoryPermissions.BinsExport, CatalogPermissions.ProductsView, PartiesPermissions.PartiesView];
            await using var desk = new ReportDesk(address, rights) { Answers = (_, _, _) => answer, Lookups = waits.Task };
            var opened = await desk.BeginAsync<TPage>();
            Assert.Equal((0, boxes), await desk.BoxesAsync());
            Assert.All(desk.Screen.Parts<MudChipSet<decimal?>>(), chips => Assert.True(chips.Disabled));
            Assert.True(desk.ExportIsOff());
            waits.SetResult();
            await opened();
            Assert.Equal((boxes, 0), await desk.BoxesAsync());
            Assert.All(desk.Screen.Parts<MudChipSet<decimal?>>(), chips => Assert.False(chips.Disabled));
            Assert.False(desk.ExportIsOff());
        }
    }

    [Fact]
    public async Task Empty_and_error_states()
    {
        await StatesAsync<IdleStockPage, IdleStockList>("/hareketsiz-stok", new([], 0, null, true), "Bu süzgece uyan hareketsiz stok yok.");
        await StatesAsync<OpenPackagingPage, OpenPackagingList>("/acik-muhafaza", new([], 0), "Açık ya da farklı muhafazalı ürün yok.");
        await StatesAsync<ExpiredReservationsPage, ExpiredReservationList>("/suresi-dolan-ayirmalar", new([], 0), "Süresi dolan ayırma yok.");

        static async Task StatesAsync<TPage, TList>(string address, TList none, string empty)
            where TPage : IComponent
        {
            foreach (var fails in new[] { false, true })
            {
                await using var desk = new ReportDesk(address, InventoryPermissions.StockView, InventoryPermissions.ReservationsView)
                {
                    Answers = (_, _, _) => Task.FromResult<object>(fails ? ApiResult<TList>.Failed(["Sunucu yanıt vermedi."]) : ApiResult<TList>.Success(none)),
                };
                await desk.OpenAsync<TPage>();
                var text = await desk.TextAsync();
                Assert.Equal((!fails, fails), (text.Contains(empty, StringComparison.Ordinal), text.Contains("Sunucu yanıt vermedi.", StringComparison.Ordinal)));
            }
        }
    }

    [Fact]
    public async Task More_button_appends_the_next_page()
    {
        await using var desk = new ReportDesk("/hareketsiz-stok", InventoryPermissions.StockView) { Answers = (_, _, skip) => IdleList(2, null, true, Idle(skip == 0 ? "6004" : "6205")) };
        await desk.OpenAsync<IdleStockPage>();
        await desk.Screen.ClickAsync("Daha fazla göster (1 / 2)");
        Assert.Equal([0, 1], desk.Asked.Select(a => a.Skip));
        Assert.Equal(["6004", "6205"], desk.Screen.Parts<MudTable<IdleStockRow>>().Single().Items!.Select(r => r.Designation));
        Assert.DoesNotContain("Daha fazla göster", await desk.TextAsync(), StringComparison.Ordinal);
    }

    private static Task ChipAsync(ReportDesk desk, decimal days) =>
        desk.Screen.RunAsync(() => desk.Screen.Parts<Otomasyon.Web.Ui.Layout.FacetChips<decimal?>>().Single().SelectedChanged.InvokeAsync(days));
}
