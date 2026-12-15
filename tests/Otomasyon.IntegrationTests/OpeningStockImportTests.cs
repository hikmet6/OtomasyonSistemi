using System.Globalization;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.SharedKernel;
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
        Assert.Contains("1 satırda muhafaza yazılı ama kategori takip etmiyor; Belirtilmemiş yazıldı: 2. satır.", report.Warnings);
        Assert.Contains("1 satırda Ana kod, Tam koddan okunanla uyuşmuyor: 4. satır (6204 ↔ 6004); kart tam koddan okunan ana kodla açılır.", report.Warnings);
    }

    [Fact]
    public async Task The_opening_date_is_the_screens_and_a_future_or_unreadable_one_is_refused_before_reading()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var file = ExcelTestData.Xlsx(Headers, Row(world, "6501", "1", "AA01"), Row(world, "6502", "1", "AA01", date: "01.09.2026"));
        var opening = Today.AddDays(-14);

        var report = await world.Admin.TryAsync(Key, file, $"&openingDate={opening:yyyy-MM-dd}");
        using var future = await world.Admin.PostAsync(
            $"/api/excel/imports/{Key}?commit=false&openingDate={Today.AddDays(1):yyyy-MM-dd}", ExcelTestData.Upload(file), Ct);
        using var unreadable = await world.Admin.PostAsync($"/api/excel/imports/{Key}?commit=false&openingDate=dun", ExcelTestData.Upload(file), Ct);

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
        var file = ExcelTestData.Xlsx(
            Headers,
            Row(world, "6004 ZZ G100 C3", "5", "AA01", brand: "ORS", category: category),
            Row(world, "6205 2RS HV7", "4", "AA01", brand: "SKF", category: category),
            Row(world, "6206 2RS HV7", "4", "AA01", brand: "SKF", category: category),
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
}
