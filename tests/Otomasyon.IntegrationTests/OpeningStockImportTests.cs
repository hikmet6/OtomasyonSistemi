using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Excel;
using static Otomasyon.IntegrationTests.InventoryTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The "Açılış stoğu" Excel template (issue 14): the owner's stock file read under its own headers, every rule of the
/// brief (K1-K10) answered on its row, and the write through the stock posting service.
/// </summary>
public sealed class OpeningStockImportTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string Key = "acilis-stogu";

    private static readonly string[] Headers =
        ["Marka", "Kategori", "Ana kod", "Tam kod", "Miktar", "Birim", "Muhafaza durumu", "Raf kodu", "Lokasyon kodu", "Giriş tarihi"];

    private static readonly string[] OwnerHeaders =
        ["Marka", "Tür", "Ürün Kodu", "Ürün Adı", "Stok", "Birim", "Muhafaza_Durumu", "Raf kodu", "Lokasyon", "Üretim Tarihi"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly Today => IstanbulTime.DayOf(DateTimeOffset.UtcNow);

    private static string Day(DateOnly date) => date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    /// <summary>A file row in the column order of <see cref="Headers"/> (the owner's file has the same order).</summary>
    private static string[] Row(
        StockWorld world, string designation, string quantity, string shelf, string condition = "", string? brand = null, string? category = null,
        string? unit = null, string baseCode = "", string date = "", string? location = null) =>
        [brand ?? world.Brand.Name, category ?? world.Bearings.CodePrefix, baseCode, designation, quantity, unit ?? world.Piece.Name, condition, shelf,
            location ?? world.Branch.Code, date];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_owners_file_is_read_under_its_own_headers_and_the_dry_run_counts_without_writing(bool owners)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var card = await world.BearingAsync("6305 ZZ");
        var code = world.Branch.Code;
        var file = ExcelTestData.Xlsx(
            owners ? OwnerHeaders : Headers,
            Row(world, "6004 ZZ C3", "2", "ZZ07", "Kutulu", baseCode: "6004", date: owners ? "01.01.2024" : ""),
            Row(world, "6004-zz-c3", "16", "zz07", "kutulu", date: owners ? "01.01.2025" : ""),
            Row(world, "6306", "12", "ZZ08", date: owners ? "01.03.2024" : ""),
            Row(world, "6306", "8", "ZZ08", date: owners ? "01.06.2025" : "", location: world.Branch.Name),
            Row(world, card.Designation, "3", "AA01", "Kutulu"));
        var before = await DatabaseSnapshot.TakeAsync(factory);

        var report = await world.Admin.TryAsync(Key, file);

        Assert.Empty(DatabaseSnapshot.Changed(before, await DatabaseSnapshot.TakeAsync(factory)));
        Assert.True((5, 5, 0) == (report.Rows, report.Created, report.Invalid), report.Describe());
        Assert.Contains("2 yeni kart açılacak.", report.Notes);
        Assert.Contains($"2 yeni raf açılacak: {code} / ZZ07, {code} / ZZ08.", report.Notes);
        Assert.Contains("3 parti yazılacak.", report.Notes);
        Assert.Contains("5 satır 3 bakiyede birleşir.", report.Notes);
        Assert.Contains($"Açılış tarihi {Day(Today)}: Giriş tarihi boş satırlara yazılır.", report.Notes);
        if (owners)
        {
            Assert.Contains("Tanınmayan sütun yok sayıldı: Üretim Tarihi.", report.Warnings);
        }
        else
        {
            Assert.Empty(report.Warnings);
        }
    }

    [Fact]
    public async Task Every_rule_refuses_its_own_row_and_column()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02", "AA03");
        var card = await world.BearingAsync("6305");
        var passive = await world.Admin.CreateProductAsync(new SaveProductRequest(
            world.Bearings.Id, null, world.Brand.Id, "6310 PASİF", null, world.Piece.Id, IsActive: false));
        var serial = await world.BearingAsync("6311 SERİ", tracking: TrackingType.Serial);
        using (var put = await PutBinAsync(world.Admin, world.Bin("AA02").Id, "AA02", null, isActive: false))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        await LockAsync(world.Bin("AA03").Id);
        var file = ExcelTestData.Xlsx(
            Headers,
            Row(world, card.Designation, "1", "AA01"),
            Row(world, "6401", "1", "AA01", location: "YOK-LOK"),
            Row(world, "6402", "1", "zz 10"),
            Row(world, "6403", "1", "AA02"),
            Row(world, "6404", "1", "AA03"),
            Row(world, "6405", "1", "AA01", unit: "Kova"),
            Row(world, "6406", "0", "AA01"),
            Row(world, "6407", "1,5", "AA01"),
            Row(world, "6408", "1", "AA01", "Çuvallı"),
            Row(world, "6409", "1", "AA01", date: Day(Today.AddDays(1))),
            Row(world, passive.Designation, "1", "AA01"),
            Row(world, serial.Designation, "1", "AA01"),
            Row(world, "6412", "1", "AA01", brand: ""),
            Row(world, "6413", "1", "AA01", category: "Yok Böyle Kategori"),
            Row(world, card.Designation, "1", "AA01", unit: world.Metre.Name),
            Row(world, "6415", "", "AA01"));

        var report = await world.Admin.TryAsync(Key, file);

        Assert.True((1, 15) == (report.Created, report.Invalid), report.Describe());
        var issues = report.Issues.ToDictionary(i => i.Row);
        Assert.Equal(("Lokasyon kodu", "Lokasyon bulunamadı: 'YOK-LOK' (Lokasyonlar ekranındaki kodu ya da adı yazın)."), (issues[3].Column, issues[3].Message));
        Assert.Equal("Raf kodu", issues[4].Column);
        Assert.Equal(("Raf kodu", OpeningStockImportTemplate.PassiveShelfMessage), (issues[5].Column, issues[5].Message));
        Assert.Equal(("Raf kodu", CountLockPolicy.EntryMessage), (issues[6].Column, issues[6].Message));
        Assert.Equal("Birim", issues[7].Column);
        Assert.StartsWith("Birim bulunamadı: 'Kova'", issues[7].Message, StringComparison.Ordinal);
        Assert.Equal(("Miktar", "Miktar sıfırdan büyük olmalı."), (issues[8].Column, issues[8].Message));
        Assert.Equal(("Miktar", StockQuantityRules.WholeMessage), (issues[9].Column, issues[9].Message));
        Assert.Equal("Muhafaza durumu", issues[10].Column);
        Assert.StartsWith("Muhafaza durumu bulunamadı ya da pasif: 'Çuvallı'", issues[10].Message, StringComparison.Ordinal);
        Assert.Equal(("Giriş tarihi", "Giriş tarihi ileri bir tarih olamaz."), (issues[11].Column, issues[11].Message));
        Assert.Equal(("Tam kod", OpeningStockImportTemplate.PassiveCardMessage), (issues[12].Column, issues[12].Message));
        Assert.Equal(("Tam kod", StockPosting.SerialMessage), (issues[13].Column, issues[13].Message));
        Assert.Equal(("Marka", "Marka gerekli."), (issues[14].Column, issues[14].Message));
        Assert.Equal("Kategori", issues[15].Column);
        Assert.Equal(("Birim", $"Kartın birimi {world.Piece.Name}; dosyada {world.Metre.Name}."), (issues[16].Column, issues[16].Message));
        Assert.Equal(("Miktar", "Miktar gerekli."), (issues[17].Column, issues[17].Message));
    }

    [Fact]
    public async Task Errors_name_the_owners_own_headers_and_the_template_list_shows_the_other_headers()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var serial = await world.BearingAsync("6312 SERİ", tracking: TrackingType.Serial);

        var report = await world.Admin.TryAsync(Key, ExcelTestData.Xlsx(
            OwnerHeaders, Row(world, serial.Designation, "1", "AA01"), Row(world, "6313", "0", "AA01")));
        var templates = (await world.Admin.GetFromJsonAsync<List<ImportTemplateInfo>>("/api/excel/templates", Ct))!;

        Assert.Equal(["Ürün Adı (Tam kod)", "Stok (Miktar)"], report.Issues.OrderBy(i => i.Row).Select(i => i.Column));
        var columns = templates.Single(t => t.Key == Key).Columns.ToDictionary(c => c.Header);
        Assert.Equal(["Stok"], columns["Miktar"].Aliases!);
        Assert.Equal(["Ürün Adı"], columns["Tam kod"].Aliases!);
        Assert.Empty(columns["Birim"].Aliases!);
    }

    [Fact]
    public async Task A_condition_where_the_category_does_not_track_it_and_a_disagreeing_base_code_are_warnings_not_errors()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var file = ExcelTestData.Xlsx(
            Headers,
            Row(world, "GRES-A1", "2", "AA01", "Kutulu", category: world.Grease.CodePrefix),
            Row(world, "GRES-A2", "2", "AA01", "", category: world.Grease.CodePrefix),
            Row(world, "6004 ZZ", "1", "AA01", baseCode: "6204"),
            Row(world, "6005 ZZ", "1", "AA01", baseCode: "6005"),
            Row(world, "GRES-A3", "2", "AA01", "Belirtilmemiş", category: world.Grease.CodePrefix));

        var report = await world.Admin.TryAsync(Key, file);

        Assert.True((5, 0) == (report.Created, report.Invalid), report.Describe());
        Assert.Contains("1 satırda muhafaza yazılı ama kategori takip etmiyor; Belirtilmemiş yazılacak: 2. satır.", report.Warnings);
        var written = await world.Admin.ImportAsync(Key, file);
        Assert.Contains("1 satırda muhafaza yazılı ama kategori takip etmiyor; Belirtilmemiş yazıldı: 2. satır.", written.Warnings);
        Assert.Contains("1 satırda Ana kod, Tam koddan okunanla uyuşmuyor: 4. satır (6204 ↔ 6004); kart tam koddan okunan ana kodla açılır.", report.Warnings);
    }

    [Fact]
    public async Task The_opening_date_is_the_screens_and_a_future_or_unreadable_one_is_refused_before_reading()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var file = ExcelTestData.Xlsx(Headers, Row(world, "6501", "1", "AA01"), Row(world, "6502", "1", "AA01", date: "01.09.2026"));
        var opening = Today.AddDays(-14);

        var report = await world.Admin.TryAsync(Key, file, "&" + ImportTexts.OpeningDateQuery(opening));
        using var future = await world.Admin.PostAsync(
            $"/api/excel/imports/{Key}?commit=false&{ImportTexts.OpeningDateQuery(Today.AddDays(1))}", ExcelTestData.Upload(file), Ct);
        using var unreadable = await world.Admin.PostAsync($"/api/excel/imports/{Key}?commit=false&{ImportTexts.OpeningDateParameter}=dun", ExcelTestData.Upload(file), Ct);

        Assert.Contains($"Açılış tarihi {Day(opening)}: Giriş tarihi boş satırlara yazılır.", report.Notes);
        Assert.Contains("2 parti yazılacak.", report.Notes);
        Assert.Equal(HttpStatusCode.BadRequest, future.StatusCode);
        Assert.Contains("Açılış tarihi ileri bir tarih olamaz.", await future.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, unreadable.StatusCode);
    }

    [Fact]
    public async Task The_dry_run_lists_new_brands_and_only_the_affixes_the_dictionary_lacks()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearings = await world.Admin.BearingsAsync();
        var category = bearings.Setup.Category.CodePrefix;
        var brand = CatalogTestData.NewName("Açılış Marka");
        // Brands are shared by every root of the class: these codes are this test's own (another test writes 6004 and 6205).
        var file = ExcelTestData.Xlsx(
            Headers,
            Row(world, "6005 ZZ G100 C3", "5", "AA01", brand: "ORS", category: category),
            Row(world, "6215 2RS HV7", "4", "AA01", brand: "SKF", category: category),
            Row(world, "6216 2RS HV7", "4", "AA01", brand: "SKF", category: category),
            Row(world, "6207", "1", "AA01", brand: brand, category: category));

        var report = await world.Admin.TryAsync(Key, file);

        Assert.True((4, 0) == (report.Created, report.Invalid), report.Describe());
        Assert.Contains("1 tanımsız ek var: HV7 (2 kart) (Eşdeğerlik › Tanımsız Ekler'den sözlüğe ekleyin).", report.Notes);
        Assert.DoesNotContain(report.Notes, n => n.Contains("G100", StringComparison.Ordinal));
        Assert.Contains($"1 yeni marka açılacak: {brand}.", report.Notes);
    }

    /// <summary>Puts a count lock on a shelf as a started count would (issue 12).</summary>
    private async Task LockAsync(Guid binId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var bin = await db.Bins.SingleAsync(b => b.Id == binId, Ct);
        bin.CountLockId = Guid.NewGuid();
        await db.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task The_owners_file_is_written_rows_of_one_balance_add_up_and_every_row_is_a_ledger_line()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var card = await world.BearingAsync("6305 ZZ");
        var brand = CatalogTestData.NewName("Açılış Marka");
        var file = ExcelTestData.Xlsx(
            OwnerHeaders,
            Row(world, "6004 ZZ C3", "2", "ZZ07", "Kutulu", date: "01.01.2024"),
            Row(world, "6004 ZZ C3", "16", "ZZ07", "Kutulu", date: "01.01.2025"),
            Row(world, "6306", "12", "ZZ08", date: "01.03.2024"),
            Row(world, "6306", "8", "ZZ08", date: "01.06.2025"),
            Row(world, card.Designation, "3", "AA01", "Kutulu"),
            Row(world, "6207", "1", "AA01", brand: brand));

        var report = await world.Admin.ImportAsync(Key, file);

        Assert.True((true, 6, (string?)null) == (report.Committed, report.Written, report.Stopped), report.Stopped + report.Describe());
        Assert.Equal(["AA01", "ZZ07", "ZZ08"], await ShelfCodesAsync(world.Admin, world.Branch.Id));
        var zz07 = await ContentsAsync(world, "ZZ07");
        var zz08 = await ContentsAsync(world, "ZZ08");
        var aa01 = await ContentsAsync(world, "AA01");
        var c3 = Assert.Single(zz07);
        Assert.Equal(("6004 ZZ C3", 18m, world.Boxed, Today), (c3.Designation, c3.Quantity, c3.ConditionId, c3.ReceiptDate));
        var gg = Assert.Single(zz08);
        Assert.Equal(("6306", 20m, world.Unspecified, Today), (gg.Designation, gg.Quantity, gg.ConditionId, gg.ReceiptDate));
        Assert.Equal(3m, aa01.Single(r => r.ProductId == card.Id).Quantity);
        Assert.Equal(card.RowVersion, (await world.Admin.CardAsync(card.Id)).RowVersion);
        var opened = await world.Admin.CardAsync(c3.ProductId);
        Assert.Matches($"^{world.Bearings.CodePrefix}-\\d{{6}}$", opened.InternalCode);
        Assert.Equal((TrackingType.None, "6004 ZZ C3", true), (opened.TrackingType, opened.Name, opened.IsActive));
        Assert.Contains((await world.Admin.GetFromJsonAsync<List<BrandSummary>>("/api/brands", Ct))!, b => b.Name == brand);

        var (movements, batches) = await LedgerAsync(report.ImportId);
        var movement = Assert.Single(movements);
        Assert.Equal((MovementKind.OpeningBalance, $"import-{report.ImportId:N}-0", 6), (movement.Kind, movement.IdempotencyKey, movement.Lines.Count));
        Assert.Equal([2m, 16m, 12m, 8m, 3m, 1m], movement.Lines.OrderBy(l => l.LineNo).Select(l => l.Quantity));
        Assert.Equal(4, batches.Count);
        Assert.All(batches, b => Assert.Equal((DocumentKind.OpeningImport, report.ImportId), (b.SourceDocumentKind, b.SourceDocumentId)));

        // Acceptance 2: GG01's two rows (12 + 8) are one batch of one balance, 20.
        var ggBatch = Assert.Single(batches, b => b.ProductId == gg.ProductId);
        Assert.Equal((Today, 20m), (ggBatch.ReceiptDate, (await world.QuantsAsync(gg.ProductId)).Where(q => q.BatchId == ggBatch.Id).Sum(q => q.Quantity)));
    }

    [Fact]
    public async Task The_receipt_date_is_the_cell_else_the_screens_opening_date_and_a_named_condition_is_kept()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var opening = Today.AddDays(-14);
        var received = Today.AddDays(-100);
        var file = ExcelTestData.Xlsx(
            Headers,
            Row(world, "6601", "1", "AA01", "Açık", date: Day(received)),
            Row(world, "6602", "2", "AA01", "Kutulu"));

        var report = await world.Admin.ImportAsync(Key, file, "&" + ImportTexts.OpeningDateQuery(opening));

        Assert.True(report.Written == 2, report.Stopped + report.Describe());
        var rows = await ContentsAsync(world, "AA01");
        Assert.Equal((received, world.Open), rows.Where(r => r.Designation == "6601").Select(r => (r.ReceiptDate, r.ConditionId)).Single());
        Assert.Equal((opening, world.Boxed), rows.Where(r => r.Designation == "6602").Select(r => (r.ReceiptDate, r.ConditionId)).Single());
    }

    [Fact]
    public async Task A_file_with_one_invalid_row_writes_no_brand_card_shelf_or_stock()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var file = ExcelTestData.Xlsx(
            Headers,
            Row(world, "6701", "1", "ZZ01", brand: CatalogTestData.NewName("Açılış Marka")),
            Row(world, "6702", "0", "AA01"));
        var dry = await world.Admin.TryAsync(Key, file);
        var before = await DatabaseSnapshot.TakeAsync(factory);

        using var response = await world.Admin.PostAsync(
            $"/api/excel/imports/{Key}?commit=true&expectedHash={dry.FileHash}", ExcelTestData.Upload(file), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(DatabaseSnapshot.Changed(before, await DatabaseSnapshot.TakeAsync(factory)));
    }

    [Fact]
    public async Task Fifteen_hundred_rows_at_two_locations_are_posted_in_parts_of_one_location_with_their_keys()
    {
        var world = await StockWorld.CreateAsync(factory, true);
        var second = await CreateBranchAsync(world.Admin, "S" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant());
        var rows = Enumerable.Range(0, 1500).Select(i => Row(
            world, $"7{i % 50:D3}", (1 + (i % 7)).ToString(CultureInfo.InvariantCulture), $"R{i % 40:D2}",
            location: i < 1000 ? world.Branch.Code : second.Code)).ToArray();

        var report = await world.Admin.ImportAsync(Key, ExcelTestData.Xlsx(Headers, rows));

        Assert.True(report.Written == 1500, report.Stopped + report.Describe());
        var (movements, _) = await LedgerAsync(report.ImportId);
        Assert.Equal(
            [$"import-{report.ImportId:N}-0", $"import-{report.ImportId:N}-1", $"import-{report.ImportId:N}-2"],
            movements.Select(m => m.IdempotencyKey).Order(StringComparer.Ordinal));
        Assert.All(movements, m => Assert.Equal(500, m.Lines.Count));
        Assert.Equal(rows.Sum(r => decimal.Parse(r[4], CultureInfo.InvariantCulture)), movements.Sum(m => m.Lines.Sum(l => l.Quantity)));
        Assert.Equal(40, (await ShelfCodesAsync(world.Admin, second.Id)).Count);
    }

    [Fact]
    public async Task A_neutral_affix_is_not_left_undefined_after_the_write_and_an_unknown_one_is()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearings = await world.Admin.BearingsAsync();
        var category = bearings.Setup.Category.CodePrefix;
        var file = ExcelTestData.Xlsx(
            Headers,
            Row(world, "6004 ZZ G100 C3", "5", "AA01", brand: "ORS", category: category, unit: bearings.Setup.Unit.Name),
            Row(world, "6205 2RS HV7", "4", "AA01", "Poşetli", brand: "SKF", category: category, unit: bearings.Setup.Unit.Name));

        var report = await world.Admin.ImportAsync(Key, file);
        await factory.RecomputeAsync();

        Assert.True(report.Written == 2, report.Stopped + report.Describe());
        Assert.Contains("Eşdeğerlik anahtarları arka planda hesaplanıyor.", report.Notes);
        var undefined = (await world.Admin.GetFromJsonAsync<List<Otomasyon.Modules.Catalog.Contracts.UndefinedAffix>>(
            $"/api/affixes/undefined?rootCategoryId={bearings.Setup.Category.ParentId}", Ct))!;
        Assert.Contains(undefined, a => a.Token == "HV7");
        Assert.DoesNotContain(undefined, a => a.Token.Contains("G100", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_same_file_again_is_all_unchanged_and_writes_nothing()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var file = ExcelTestData.Xlsx(
            Headers,
            Row(world, "6801 ZZ", "2", "ZZ07", "Kutulu"),
            Row(world, "6801 ZZ", "16", "ZZ07", "Kutulu"),
            Row(world, "6802", "5", "AA01"));
        var first = await world.Admin.ImportAsync(Key, file);
        var before = await DatabaseSnapshot.TakeAsync(factory);

        var dry = await world.Admin.TryAsync(Key, file);
        var again = await world.Admin.ImportAsync(Key, file);

        Assert.True(first.Written == 3, first.Stopped + first.Describe());
        Assert.Equal((0, 3, 0), (dry.Created, dry.Unchanged, dry.Invalid));
        Assert.Equal((0, 3, 0, 0), (again.Created, again.Unchanged, again.Invalid, again.Written));
        Assert.Empty(DatabaseSnapshot.Changed(before, await DatabaseSnapshot.TakeAsync(factory)));
    }

    [Fact]
    public async Task A_changed_file_cannot_open_a_card_on_a_shelf_again_but_a_new_pair_passes()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var original = ExcelTestData.Xlsx(
            Headers,
            Row(world, "6901 ZZ", "2", "ZZ07", "Kutulu"),
            Row(world, "6901 ZZ", "16", "ZZ07", "Kutulu"),
            Row(world, "6902", "5", "AA01"));
        Assert.Equal(3, (await world.Admin.ImportAsync(Key, original)).Written);
        var changed = ExcelTestData.Xlsx(
            Headers,
            Row(world, "6901 ZZ", "2", "ZZ07", "Kutulu"),
            Row(world, "6901 ZZ", "17", "ZZ07", "Kutulu"),
            Row(world, "6902", "5", "AA01"),
            Row(world, "6902", "1", "ZZ07"),
            Row(world, "6903", "1", "ZZ07"));

        var report = await world.Admin.TryAsync(Key, changed);

        Assert.True((2, 3) == (report.Created, report.Invalid), report.Describe());
        Assert.Equal([2, 3, 4], report.Issues.Select(i => i.Row));
        Assert.Equal(
            OpeningStockRules.AlreadyOpened(world.Branch.Code, "ZZ07", Today),
            report.Issues.Single(i => i.Row == 2).Message);
        Assert.Equal(OpeningStockRules.AlreadyOpened(world.Branch.Code, "AA01", Today), report.Issues.Single(i => i.Row == 4).Message);
    }

    [Fact]
    public async Task A_very_old_receipt_date_is_a_warning_and_a_shelf_the_import_opens_says_so_in_its_note()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");

        var report = await world.Admin.ImportAsync(Key, ExcelTestData.Xlsx(
            Headers, Row(world, "6945", "1", "AA01", date: "01.09.1999"), Row(world, "6946", "1", "ZN01", date: "01.09.2006")));

        Assert.True(report.Written == 2, report.Stopped + report.Describe());
        Assert.Contains(OpeningStockRules.VeryOldDateWarning([2]), report.Warnings);
        var bins = await ListAsync(world.Admin, world.Branch.Id);
        Assert.Equal(OpeningStockImportTemplate.ShelfNote, bins.Single(b => b.Code == "ZN01").Note);
        Assert.Null(bins.Single(b => b.Code == "AA01").Note);
    }

    [Fact]
    public async Task A_lot_tracked_card_is_written_without_a_lot_and_said_so()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var lot = await world.BearingAsync("6940 LOT", tracking: TrackingType.Lot);

        var report = await world.Admin.ImportAsync(Key, ExcelTestData.Xlsx(Headers, Row(world, "6941", "1", "AA01"), Row(world, lot.Designation, "2", "AA01")));

        Assert.True(report.Written == 2, report.Stopped + report.Describe());
        Assert.Contains(OpeningStockRules.LotWarning([3]), report.Warnings);
        var quant = Assert.Single(await world.QuantsAsync(lot.Id));
        Assert.Null((await world.BatchAsync(quant.BatchId)).LotNo);
    }

    [Fact]
    public async Task A_card_opened_earlier_on_another_shelf_passes_with_a_warning_naming_that_shelf()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        Assert.Equal(2, (await world.Admin.ImportAsync(Key, ExcelTestData.Xlsx(
            Headers, Row(world, "6931 ZZ", "18", "AA70"), Row(world, "6932", "1", "AA01")))).Written);

        // The shelf was mistyped: the corrected file names AA07 for the first card; 6933 is new.
        var report = await world.Admin.TryAsync(Key, ExcelTestData.Xlsx(
            Headers, Row(world, "6931 ZZ", "18", "AA07"), Row(world, "6933", "1", "AA01")));

        Assert.True((2, 0) == (report.Created, report.Invalid), report.Describe());
        Assert.Contains(OpeningStockRules.OtherShelfWarning([(2, "6931 ZZ", $"{world.Branch.Code} / AA70")]), report.Warnings);
    }

    [Fact]
    public async Task The_dry_run_counts_the_base_codes_only_of_rows_that_will_be_written()
    {
        // Browser check B1: a refused row's new card opens nothing, so its base code is not news either.
        var world = await StockWorld.CreateAsync(factory, true, "AA01");

        var report = await world.Admin.TryAsync(Key, ExcelTestData.Xlsx(
            Headers, Row(world, "7712 ZZ", "1", "AA01"), Row(world, "7713 ZZ", "0", "AA01"), Row(world, "7714 ZZ", "1", "AA01", unit: "Kova")));

        Assert.Equal(2, report.Invalid);
        Assert.Contains("1 yeni ana kod açılacak.", report.Notes);
    }

    [Fact]
    public async Task A_card_opened_earlier_in_another_location_is_no_warning()
    {
        // Review F-2: a store and a depot are opened with separate files; the same card in both is the normal case.
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var store = await InventoryTestData.CreateBranchAsync(world.Admin, "M" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant());
        Assert.Equal(1, (await world.Admin.ImportAsync(Key, ExcelTestData.Xlsx(Headers, Row(world, "6934 ZZ", "4", "AA01")))).Written);

        var report = await world.Admin.TryAsync(Key, ExcelTestData.Xlsx(Headers, Row(world, "6934 ZZ", "2", "MA01", location: store.Code)));

        Assert.True((1, 0) == (report.Created, report.Invalid), report.Describe());
        Assert.DoesNotContain(report.Warnings, w => w.Contains("başka bir rafa", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Writing_a_changed_file_that_opens_a_pair_again_is_refused_and_writes_nothing()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        Assert.Equal(2, (await world.Admin.ImportAsync(Key, ExcelTestData.Xlsx(
            Headers, Row(world, "6921 ZZ", "2", "AA01"), Row(world, "6922", "5", "AA01")))).Written);
        var before = await DatabaseSnapshot.TakeAsync(factory);

        var report = await world.Admin.ImportAsync(Key, ExcelTestData.Xlsx(
            Headers, Row(world, "6921 ZZ", "3", "AA01"), Row(world, "6923", "1", "AA01")));

        Assert.True((false, 0, 1) == (report.Committed, report.Written, report.Invalid), report.Describe());
        Assert.StartsWith("1 satırda hata var; hiçbir satır yazılmadı", report.Stopped, StringComparison.Ordinal);
        Assert.Equal(OpeningStockRules.AlreadyOpened(world.Branch.Code, "AA01", Today), Assert.Single(report.Issues).Message);
        Assert.Empty(DatabaseSnapshot.Changed(before, await DatabaseSnapshot.TakeAsync(factory)));
    }

    [Fact]
    public async Task A_reversed_opening_does_not_hold_the_pair_and_the_seeds_opening_does()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var card = await world.BearingAsync("6905");
        var first = await world.Admin.ImportAsync(Key, ExcelTestData.Xlsx(Headers, Row(world, card.Designation, "4", "AA01")));
        var (movements, _) = await LedgerAsync(first.ImportId);
        var reversed = await world.ReverseAsync(Assert.Single(movements).Id, "Açılış yanlış dosyayla yazıldı");
        Assert.True(reversed.Succeeded, reversed.Failure?.ToString());
        await world.PostedAsync(new PostingRequest(
            MovementKind.OpeningBalance,
            [new PostingLine(card.Id, 3, To: new StockTarget(world.Bin("AA02").Id))],
            Document: new DocumentRef(DocumentKind.OpeningImport, DevStockSeedEndpoints.SeedDocument)));

        var report = await world.Admin.TryAsync(
            Key, ExcelTestData.Xlsx(Headers, Row(world, card.Designation, "5", "AA01"), Row(world, card.Designation, "5", "AA02")));

        Assert.True((1, 1) == (report.Created, report.Invalid), report.Describe());
        Assert.Equal(OpeningStockRules.AlreadyOpened(world.Branch.Code, "AA02", Today), Assert.Single(report.Issues).Message);
        Assert.Equal(3, Assert.Single(report.Issues).Row);
    }

    [Fact]
    public async Task Quantities_are_written_in_the_rows_unit_an_extra_unit_converted_and_a_fractional_unit_kept()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Kutu"));
        var card = await world.BearingAsync("6995", units: [new ProductUnit(box.Id, 10)]);
        var file = ExcelTestData.Xlsx(
            Headers,
            Row(world, card.Designation, "2", "AA01", unit: box.Name),
            Row(world, "6997", "3", "AA01"),
            Row(world, "GRES-K1", "1,5", "AA01", category: world.Grease.CodePrefix, unit: world.Metre.Name));

        var report = await world.Admin.ImportAsync(Key, file);

        Assert.True(report.Written == 3, report.Stopped + report.Describe());
        var (movements, _) = await LedgerAsync(report.ImportId);
        var lines = Assert.Single(movements).Lines.OrderBy(l => l.LineNo).ToList();
        Assert.Equal((card.Id, 20m, box.Id, 2m), (lines[0].ProductId, lines[0].Quantity, lines[0].EnteredUnitId, lines[0].EnteredQuantity));
        Assert.Equal((3m, world.Piece.Id, 3m), (lines[1].Quantity, lines[1].EnteredUnitId, lines[1].EnteredQuantity));
        Assert.Equal((1.5m, world.Metre.Id, 1.5m), (lines[2].Quantity, lines[2].EnteredUnitId, lines[2].EnteredQuantity));
        var shelf = await ContentsAsync(world, "AA01");
        Assert.Equal(20m, shelf.Single(r => r.ProductId == card.Id).Quantity);
        Assert.Equal(1.5m, shelf.Single(r => r.Designation == "GRES-K1").Quantity);
    }

    [Fact]
    public async Task A_new_card_named_in_two_units_is_refused_on_the_later_row()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");

        var report = await world.Admin.TryAsync(Key, ExcelTestData.Xlsx(
            Headers,
            Row(world, "6998", "2", "AA01"),
            Row(world, "6998", "1", "AA01", unit: world.Metre.Name)));

        Assert.True((1, 1) == (report.Created, report.Invalid), report.Describe());
        var issue = Assert.Single(report.Issues);
        Assert.Equal((3, "Birim", $"Kartın birimi {world.Piece.Name}; dosyada {world.Metre.Name}."), (issue.Row, issue.Column, issue.Message));
    }

    [Fact]
    public async Task Rows_naming_two_locations_whose_texts_fold_alike_are_posted_each_to_its_own_location()
    {
        var world = await StockWorld.CreateAsync(factory, true);
        var tail = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var byCode = await CreateBranchAsync(world.Admin, "SB" + tail, name: CatalogTestData.NewName("Depo"));
        var byName = await CreateBranchAsync(world.Admin, "N" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant(), name: "Şb" + tail.ToLowerInvariant());

        // "Şb…" is the second location's name and "SB…" the first one's code: one folded text, two locations.
        var report = await world.Admin.ImportAsync(Key, ExcelTestData.Xlsx(
            Headers,
            Row(world, "6990", "2", "AA01", location: byName.Name),
            Row(world, "6991", "3", "AA01", location: byCode.Code)));

        Assert.True(report.Written == 2, report.Stopped + report.Describe());
        Assert.Equal((2m, 3m), (await BranchQuantityAsync(byName.Id), await BranchQuantityAsync(byCode.Id)));
    }

    private async Task<decimal> BranchQuantityAsync(Guid branchId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().StockQuants
            .Where(q => q.BranchId == branchId).SumAsync(q => q.Quantity, Ct);
    }

    [Fact]
    public async Task The_same_file_after_its_opening_was_reversed_is_refused_with_the_way_to_write_it_again()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var file = ExcelTestData.Xlsx(Headers, Row(world, "6980", "4", "AA01"), Row(world, "6981", "2", "AA01"));
        var first = await world.Admin.ImportAsync(Key, file);
        var (movements, _) = await LedgerAsync(first.ImportId);
        Assert.True((await world.ReverseAsync(Assert.Single(movements).Id, "Açılış yanlış dosyayla yazıldı")).Succeeded);

        var again = await world.Admin.TryAsync(Key, file);

        Assert.True((0, 0, 2) == (again.Created, again.Unchanged, again.Invalid), again.Describe());
        Assert.All(again.Issues, i => Assert.Equal(OpeningStockImportTemplate.ReversedPartMessage, i.Message));
    }

    [Fact]
    public async Task Another_movement_carrying_a_parts_key_does_not_make_the_part_written()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var card = await world.BearingAsync("6960");
        var file = ExcelTestData.Xlsx(Headers, Row(world, "6961", "1", "AA01"));
        var first = await world.Admin.TryAsync(Key, file);
        await world.PostedAsync(new PostingRequest(
            MovementKind.Receipt,
            [new PostingLine(card.Id, 1, To: new StockTarget(world.Bin("AA01").Id), Batch: world.Bought())],
            IdempotencyKey: OpeningStockRules.PartKey(first.ImportId, 0)));

        var again = await world.Admin.TryAsync(Key, file);

        Assert.True((1, 0) == (again.Created, again.Unchanged), again.Describe());
    }

    [Fact]
    public async Task Written_parts_that_do_not_match_the_files_parts_refuse_the_whole_file()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var card = await world.BearingAsync("6970");
        var fewer = ExcelTestData.Xlsx(Headers, Row(world, "6971", "1", "AA01"), Row(world, "6972", "1", "AA01"));
        var unknown = ExcelTestData.Xlsx(Headers, Row(world, "6973", "1", "AA01"));
        foreach (var (file, part) in new[] { (fewer, 0), (unknown, 3) })
        {
            // A part posted under this import's key by an earlier version of the partition: one line, or a part the file has not.
            var importId = (await world.Admin.TryAsync(Key, file)).ImportId;
            await world.PostedAsync(new PostingRequest(
                MovementKind.OpeningBalance,
                [new PostingLine(card.Id, 1, To: new StockTarget(world.Bin("AA01").Id))],
                OpeningStockRules.PartKey(importId, part),
                Document: new DocumentRef(DocumentKind.OpeningImport, importId)));
        }

        foreach (var file in new[] { fewer, unknown })
        {
            using var dry = await world.Admin.PostAsync($"/api/excel/imports/{Key}?commit=false", ExcelTestData.Upload(file), Ct);
            using var write = await world.Admin.PostAsync(
                $"/api/excel/imports/{Key}?commit=true&expectedHash={ImportEngineHash(file)}", ExcelTestData.Upload(file), Ct);

            Assert.Equal(HttpStatusCode.BadRequest, dry.StatusCode);
            Assert.Equal(
                OpeningStockImportTemplate.ResumeMismatchMessage,
                (await dry.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ValidationProblemDetails>(Ct))!.Errors["file"].Single());
            Assert.Equal(HttpStatusCode.BadRequest, write.StatusCode);
        }

        Assert.Equal(2m, await world.QuantityAsync(card.Id, "AA01"));
    }

    [Fact]
    public async Task A_written_part_of_the_right_size_but_other_rows_refuses_the_whole_file()
    {
        // Review F-1: a code change that moves rows between full parts keeps every part's size; the rows' fingerprint does not.
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var card = await world.BearingAsync("6980");
        var file = ExcelTestData.Xlsx(Headers, Row(world, "6981", "1", "AA01"));
        var importId = (await world.Admin.TryAsync(Key, file)).ImportId;
        await world.PostedAsync(new PostingRequest(
            MovementKind.OpeningBalance,
            [new PostingLine(card.Id, 1, To: new StockTarget(world.Bin("AA01").Id))],
            OpeningStockRules.PartKey(importId, 0),
            Document: new DocumentRef(DocumentKind.OpeningImport, importId),
            Note: OpeningStockRules.PartNote(Today, OpeningStockRules.PartFingerprint([3]))));

        using var dry = await world.Admin.PostAsync($"/api/excel/imports/{Key}?commit=false", ExcelTestData.Upload(file), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, dry.StatusCode);
        Assert.Equal(
            OpeningStockImportTemplate.ResumeMismatchMessage,
            (await dry.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ValidationProblemDetails>(Ct))!.Errors["file"].Single());
    }

    private static string ImportEngineHash(byte[] file)
    {
        using var stream = new MemoryStream(file);
        return Otomasyon.Infrastructure.Excel.ImportEngine.Hash(stream);
    }

    [Fact]
    public async Task A_user_without_operate_access_at_the_location_gets_its_rows_refused_and_one_without_the_key_a_403()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var (_, viewer) = await UserAsync(
            factory, world.Admin, "acilis-goren", [InventoryPermissions.OpeningStockImport],
            new Otomasyon.Modules.Identity.Contracts.UserBranchAccessEntry(world.Branch.Id, Otomasyon.Modules.Identity.Contracts.BranchAccessLevel.View));
        var (_, keyless) = await UserAsync(
            factory, world.Admin, "acilis-izinsiz", [InventoryPermissions.BinsImport],
            new Otomasyon.Modules.Identity.Contracts.UserBranchAccessEntry(world.Branch.Id, Otomasyon.Modules.Identity.Contracts.BranchAccessLevel.Operate));
        var file = ExcelTestData.Xlsx(Headers, Row(world, "6950", "1", "AA01"));

        var report = await viewer.TryAsync(Key, file);
        using var refused = await keyless.PostAsync($"/api/excel/imports/{Key}?commit=false", ExcelTestData.Upload(file), Ct);
        using var blank = await keyless.GetAsync($"/api/excel/templates/{Key}/file", Ct);

        var issue = Assert.Single(report.Issues);
        Assert.Equal(("Lokasyon kodu", StockPosting.NoAccessMessage), (issue.Column, issue.Message));
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, blank.StatusCode);
    }

    private async Task<List<BinContentRow>> ContentsAsync(StockWorld world, string shelf)
    {
        var bin = (await ListAsync(world.Admin, world.Branch.Id)).Single(b => b.Code == shelf);
        return [.. (await world.Admin.GetFromJsonAsync<BinContents>($"/api/stock/bins/{bin.Id}/contents", Ct))!.Rows];
    }

    /// <summary>The movements an import wrote (with their lines) and the batches it opened.</summary>
    private async Task<(List<StockMovement> Movements, List<Batch> Batches)> LedgerAsync(Guid importId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var movements = await db.StockMovements.AsNoTracking().Include(m => m.Lines)
            .Where(m => m.DocumentKind == DocumentKind.OpeningImport && m.DocumentId == importId).ToListAsync(Ct);
        var batches = await db.Batches.AsNoTracking()
            .Where(b => b.SourceDocumentKind == DocumentKind.OpeningImport && b.SourceDocumentId == importId).ToListAsync(Ct);
        return (movements, batches);
    }
}
