using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Catalog.Writing;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The card rules are one set, whichever way a card comes in (SOLID-09 C8): the same bad card is sent from the screen, through
/// the writer's import path (the check and the write), as a row of the Ürün kartları file and, where it opens a card, as a row
/// of the Açılış stoğu file, and is refused with the same words on the same field or its column.
/// </summary>
public sealed class CardRulesParityTests(StockUsageApiFactory factory) : IClassFixture<StockUsageApiFactory>
{
    private const string PriceTogether = "Liste fiyatı ve para birimi birlikte girilmeli.";
    private const string PriceRange = "Liste fiyatı sıfır ya da daha büyük bir sayı olmalı.";
    private const string SupplierMessage = "Tercih edilen tedarikçi, tedarikçi olarak işaretli, aktif bir cari olmalı.";
    private const string BrandMessage = "Marka bulunamadı ya da pasif.";
    private const string DesignationMessage = "Tam kod gerekli ve en fazla 100 karakter olabilir.";
    private const string LevelMessage = "Min ve maks sıfır ya da daha büyük bir sayı olmalı.";

    private static readonly string[] Headers =
        ["Marka", "Kategori", "Tam kod", "Ad", "Birim", "Takip tipi", "Barkodlar", "Alternatif kodlar", "Tercih edilen tedarikçi", "Liste fiyatı", "Para birimi", "Not", "Aktif", "İç kod"];

    private static readonly string[] OpeningHeaders = ["Marka", "Kategori", "Tam kod", "Miktar", "Birim", "Raf kodu", "Lokasyon kodu"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// A bad card. <paramref name="Cells"/> are the cells that say the same in the Ürün kartları file (null: the file cannot say
    /// it) over a good row; <paramref name="CellMessage"/> is what the file says when the cell itself cannot be read.
    /// </summary>
    private sealed record Bad(SaveProductRequest Request, string Field, string Message, params (string Column, string Value)[]? Cells)
    {
        /// <summary>The card it changes; null for a new one.</summary>
        public ProductSummary? Card { get; init; }

        /// <summary>What the import path says, where it is not said letter for letter as on the screen.</summary>
        public string? FileMessage { get; init; }

        public string? CellMessage { get; init; }

        /// <summary>Whether a row of the opening stock file opens this card too, and its own words when the cell cannot be read.</summary>
        public bool Opens { get; init; }

        public string? OpeningMessage { get; init; }
    }

    public static TheoryData<string> New =>
    [
        "no full code", "full code too long", "name too long", "name only marks", "tracking unknown", "note too long",
        "base code unknown", "base code of another category", "base code not the one of the full code", "base code cannot be opened",
        "no category", "category unknown", "brand unknown", "brand passive", "unit unknown",
        "price without currency", "currency without price", "price below zero", "price too large", "currency unknown",
        "supplier unknown", "supplier is a customer", "supplier passive",
        "barcode too long", "barcode twice", "too many barcodes", "barcode of another card", "barcode of another card in other letters",
        "alternative code blank", "alternative code too long", "alternative code kind unknown", "too many alternative codes",
        "extra unit is the base unit", "extra unit factor zero", "extra unit factor too large", "extra unit twice", "extra unit unknown", "too many extra units",
        "minimum below zero", "maximum too large", "minimum above maximum", "location twice", "location unknown",
    ];

    public static TheoryData<string> Changed =>
    [
        "to a passive brand", "to a passive supplier", "to the barcode of another card", "to a full code of another base code",
        "stocked, to another unit", "stocked, to another tracking", "stocked, without its extra unit", "stocked, with another factor",
    ];

    [Theory]
    [MemberData(nameof(New))]
    public async Task A_bad_new_card_is_refused_alike_from_the_screen_and_from_a_file(string name)
    {
        var world = await WorldAsync();
        await RefusedAlikeAsync(world, NewCard(name, world));
    }

    [Theory]
    [MemberData(nameof(Changed))]
    public async Task A_bad_change_is_refused_alike_from_the_screen_and_from_a_file(string name)
    {
        var world = await WorldAsync();
        await RefusedAlikeAsync(world, await ChangeAsync(name, world));
    }

    [Fact]
    public async Task A_card_keeps_its_passive_brand_and_supplier_and_its_barcodes_both_ways()
    {
        var world = await WorldAsync();
        var card = world.Old;
        var request = RequestOf(card) with { Note = "Ekrandan", Barcodes = [card.Barcodes[0].ToLowerInvariant()] };

        using (var screen = await world.Admin.PutAsJsonAsync($"/api/products/{card.Id}", request, Ct))
        {
            Assert.True(screen.IsSuccessStatusCode, await screen.Content.ReadAsStringAsync(Ct));
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var writer = scope.ServiceProvider.GetRequiredService<ProductWriter>();
        List<BulkCard> cards = [new(request with { Note = "Dosyadan" }, card.Id)];
        Assert.Null(Assert.Single(await writer.ValidateManyAsync(cards, canSetPrice: true, null, Ct)).Error);
        Assert.Null(Assert.Single(await writer.WriteManyAsync(cards, canSetPrice: true, Ct)).Error);
        await writer.BulkFinishedAsync(Ct);

        var file = ExcelTestData.Xlsx(Headers, Cells(("Marka", world.PassiveBrand.Name), ("Not", "Excel"), ("İç kod", card.InternalCode)));
        var report = await world.Admin.ImportAsync("urun-kartlari", file, "&mode=update");
        Assert.True(report is { Committed: true, Updated: 1 }, report.Describe());
        var after = (await world.Admin.GetFromJsonAsync<ProductSummary>($"/api/products/{card.Id}", Ct))!;
        Assert.Equal((card.BrandId, card.PreferredSupplierId, "Excel"), (after.BrandId, after.PreferredSupplierId, after.Note));
        Assert.Equal(card.Barcodes, after.Barcodes);
    }

    [Fact]
    public async Task A_card_with_many_faults_names_them_in_the_same_order_both_ways()
    {
        var world = await WorldAsync();
        var supplier = Guid.NewGuid();
        var request = new SaveProductRequest(
            Guid.NewGuid(), null, Guid.NewGuid(), new string('6', 101), new string('a', 201), Guid.NewGuid(), (TrackingType)7, supplier, 5, null, new string('n', 501),
            Barcodes: ["A-1", "a-1"], AltCodes: [new("-", AltCodeKind.Other)], Units: [new(Guid.NewGuid(), 0)], LocationLevels: [new(world.Branch.Id, 2, 1)]);
        (string Field, Func<SaveProductRequest, SaveProductRequest> Mend)[] order =
        [
            ("designation", r => r with { Designation = "6204" }),
            ("name", r => r with { Name = null }),
            ("trackingType", r => r with { TrackingType = TrackingType.None }),
            ("note", r => r with { Note = null, BaseCodeId = Guid.NewGuid() }),
            ("baseCodeId", r => r with { BaseCodeId = null }),
            ("categoryId", r => r with { CategoryId = world.Setup.Category.Id }),
            ("brandId", r => r with { BrandId = world.Setup.Brand.Id }),
            ("unitId", r => r with { UnitId = world.Setup.Unit.Id, BaseCodeId = world.Code6205.Id }),
            ("baseCodeId", r => r with { BaseCodeId = null }),
            ("listPrice", r => r with { Currency = "GBP" }),
            ("currency", r => r with { Currency = "TRY" }),
            ("preferredSupplierId", r => r with { PreferredSupplierId = null }),
            ("barcodes", r => r with { Barcodes = null }),
            ("altCodes", r => r with { AltCodes = null }),
            ("units", r => r with { Units = null }),
            ("locationLevels", r => r with { LocationLevels = null }),
        ];

        foreach (var (field, mend) in order)
        {
            using var screen = await world.Admin.PostAsJsonAsync("/api/products", request, Ct);
            Assert.Equal(field, (await RefusalAsync(screen)).Field);
            Assert.Equal(field, (await CheckedAsync(new BulkCard(request)))?.Field);
            request = mend(request);
        }

        Assert.Null(await CheckedAsync(new BulkCard(request)));
        using var good = await world.Admin.PostAsJsonAsync("/api/products", request, Ct);
        Assert.Equal(HttpStatusCode.Created, good.StatusCode);
    }

    /// <summary>The one rule only a file has: two of its cards cannot have one barcode. The database would say it is another card's.</summary>
    [Fact]
    public async Task A_barcode_written_on_two_cards_of_one_file_is_refused_in_words_of_its_own()
    {
        var world = await WorldAsync();
        var file = ExcelTestData.Xlsx(
            Headers, Cells(Good(world, "6301", ("Barkodlar", "IKI-1"))), Cells(Good(world, "6302", ("Barkodlar", "iki-1"))));

        var report = await world.Admin.ImportAsync("urun-kartlari", file);

        Assert.Equal((false, 1), (report.Committed, report.Invalid));
        var issue = Assert.Single(report.Issues);
        Assert.Equal((3, "Barkodlar", "\"iki-1\" barkodu dosyada başka bir kartta da yazılı."), (issue.Row, issue.Column, issue.Message));
    }

    /// <summary>
    /// The database takes more barcodes for one than letters in another case: full-width digits, and the invisible characters that
    /// come along with copied text. The dry run says so in the row, instead of the write refusing every row of the part.
    /// </summary>
    [Theory]
    [InlineData("full-width digits")]
    [InlineData("a byte order mark")]
    [InlineData("a direction mark")]
    public async Task A_barcode_only_the_database_takes_for_another_cards_is_refused_in_its_own_row(string name)
    {
        var world = await WorldAsync();
        var (plain, odd) = (Digits(), Digits());
        await world.Admin.CreateProductAsync(world.New("6304") with { Barcodes = [plain] });
        await world.Admin.CreateProductAsync(world.New("6304 ZZ") with { Barcodes = [Spelled(name, odd)] });
        var before = await StateAsync();

        foreach (var (stored, typed) in new[] { (plain, Spelled(name, plain)), (Spelled(name, odd), odd) })
        {
            var card = world.New("6305") with { Barcodes = [typed] };
            using var screen = await world.Admin.PostAsJsonAsync("/api/products", card, Ct);
            Assert.Equal(("barcodes", $"\"{stored}\" barkodu başka bir kartta kayıtlı."), await RefusalAsync(screen));
            var refusal = WriteError.Invalid("barcodes", $"\"{typed}\" barkodu başka bir kartta kayıtlı.");
            Assert.Equal(refusal, await CheckedAsync(new BulkCard(card)));
            Assert.Equal(refusal, await WrittenAsync(new BulkCard(card)));

            var report = await world.Admin.ImportAsync(
                "urun-kartlari", ExcelTestData.Xlsx(Headers, Cells(Good(world, "6306", ("Barkodlar", Digits()))), Cells(Good(world, "6305", ("Barkodlar", typed)))));
            RefusedRow(report, refusal.Message!, "barcodes");
            Assert.Equal(3, report.Issues[0].Row);
        }

        Assert.Equal(before, await StateAsync());
    }

    [Theory]
    [InlineData("full-width digits")]
    [InlineData("a byte order mark")]
    public async Task A_barcode_only_the_database_takes_for_one_of_the_same_file_or_card_is_refused_in_its_own_row(string name)
    {
        var world = await WorldAsync();
        var digits = Digits();
        var odd = Spelled(name, digits);
        foreach (var (first, second) in new[] { (digits, odd), (odd, digits) })
        {
            var twice = $"\"{second}\" barkodu dosyada başka bir kartta da yazılı.";
            var report = await world.Admin.ImportAsync("urun-kartlari", ExcelTestData.Xlsx(
                Headers, Cells(Good(world, "6307", ("Barkodlar", first))), Cells(Good(world, "6308", ("Barkodlar", second)))));
            RefusedRow(report, twice, "barcodes");
            Assert.Equal(3, report.Issues[0].Row);

            // The same over two parts of one dry run.
            await using var scope = factory.Services.CreateAsyncScope();
            var writer = scope.ServiceProvider.GetRequiredService<ProductWriter>();
            Assert.Null(Assert.Single(await writer.ValidateManyAsync([new BulkCard(world.New("6307") with { Barcodes = [first] })], canSetPrice: true, null, Ct)).Error);
            Assert.Equal(twice, Assert.Single(await writer.ValidateManyAsync([new BulkCard(world.New("6308") with { Barcodes = [second] })], canSetPrice: true, null, Ct)).Error?.Message);
        }

        var both = world.New("6309") with { Barcodes = [digits, odd] };
        var refusal = WriteError.Invalid("barcodes", $"\"{odd}\" barkodu birden çok kez yazılmış.");
        using var screen = await world.Admin.PostAsJsonAsync("/api/products", both, Ct);
        Assert.Equal(("barcodes", refusal.Message), await RefusalAsync(screen));
        Assert.Equal(refusal, await CheckedAsync(new BulkCard(both)));
        Assert.Equal(refusal, await WrittenAsync(new BulkCard(both)));

        // A file adds its barcodes to those the card has: here the one it has already, spelled otherwise.
        var card = await world.Admin.CreateProductAsync(world.New("6309") with { Barcodes = [digits] });
        var update = await world.Admin.ImportAsync(
            "urun-kartlari", ExcelTestData.Xlsx(Headers, Cells(("Barkodlar", odd), ("İç kod", card.InternalCode))), "&mode=update");
        RefusedRow(update, refusal.Message!, "barcodes");
    }

    /// <summary>Only the database says what is one barcode: one it keeps apart from another card's goes in, from a file as from the screen.</summary>
    [Fact]
    public async Task A_barcode_the_database_keeps_apart_is_written_as_it_is()
    {
        var world = await WorldAsync();
        var digits = Digits();
        await world.Admin.CreateProductAsync(world.New("6321") with { Barcodes = [digits] });
        var (screen, file) = (digits + "\u200B", "\u200B" + digits);

        var saved = await world.Admin.CreateProductAsync(world.New("6322") with { Barcodes = [screen] });
        var card = new BulkCard(world.New("6323") with { Barcodes = [file] });

        Assert.Equal([screen], saved.Barcodes);
        Assert.Null(await CheckedAsync(card));
        Assert.Null(await WrittenAsync(card));
    }

    private static string Digits() => Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string Spelled(string name, string digits) => name switch
    {
        "full-width digits" => string.Concat(digits.Select(c => (char)(c - '0' + '\uFF10'))),
        "a byte order mark" => "\uFEFF" + digits,
        _ => digits + "\u200E",
    };

    /// <summary>Wanted too (ADR 0011): only a file looks for the card by its brand and full code; the screen opens a second one.</summary>
    [Fact]
    public async Task A_card_with_the_brand_and_full_code_of_another_is_opened_by_the_screen_and_the_same_card_in_a_file()
    {
        var world = await WorldAsync();
        await world.Admin.CreateProductAsync(world.New("6303 ZZ"));

        using var screen = await world.Admin.PostAsJsonAsync("/api/products", world.New("6303-zz"), Ct);
        var report = await world.Admin.TryAsync("urun-kartlari", ExcelTestData.Xlsx(Headers, Cells(Good(world, "6303-zz"))));

        Assert.Equal(HttpStatusCode.Created, screen.StatusCode);
        Assert.Equal((0, 1, 0), (report.Created, report.Unchanged, report.Invalid));
    }

    [Fact]
    public async Task A_card_that_is_not_there_is_not_found_both_ways()
    {
        var world = await WorldAsync();
        var id = Guid.NewGuid();

        using var screen = await world.Admin.PutAsJsonAsync($"/api/products/{id}", world.New("6204"), Ct);

        Assert.Equal(HttpStatusCode.NotFound, screen.StatusCode);
        Assert.Equal(WriteError.NotFound, await CheckedAsync(new BulkCard(world.New("6204"), id)));
        Assert.Equal(WriteError.NotFound, await WrittenAsync(new BulkCard(world.New("6204"), id)));
    }

    private static Bad NewCard(string name, World world)
    {
        var card = world.New("6204 " + name[..1].ToUpperInvariant() + "1");
        var level = world.Branch.Id;
        return name switch
        {
            "no full code" => new(card with { Designation = " . - " }, "designation", DesignationMessage, ("Tam kod", " . - ")) { Opens = true, OpeningMessage = "Tam kod gerekli." },
            "full code too long" => new(card with { Designation = new string('6', 101) }, "designation", DesignationMessage, ("Tam kod", new string('6', 101))) { Opens = true },
            "name too long" => new(card with { Name = new string('a', 201) }, "name", "Ad en fazla 200 karakter olabilir.", ("Ad", new string('a', 201))),
            "name only marks" => new(card with { Name = "\u0301" }, "name", "Ad yalnızca işaretlerden oluşamaz.", ("Ad", "\u0301")),
            "tracking unknown" => new(card with { TrackingType = (TrackingType)7 }, "trackingType", "Takip tipi Yok, Lot ya da Seri olmalı.", ("Takip tipi", "Bazen"))
            {
                CellMessage = "Takip tipi Yok, Lot ya da Seri olmalı: 'Bazen'.",
            },
            "note too long" => new(card with { Note = new string('n', 501) }, "note", "Not en fazla 500 karakter olabilir.", ("Not", new string('n', 501))),

            // A file never names a base code of a new card (K5): it is read from the full code.
            "base code unknown" => new(card with { BaseCodeId = Guid.NewGuid() }, "baseCodeId", "Ana kod bulunamadı.", null),
            "base code of another category" => new(card with { CategoryId = world.Belts.Id, BaseCodeId = world.Code6205.Id }, "baseCodeId", "Ana kod seçilen kategoriye ait değil.", null),
            "base code not the one of the full code" => new(
                card with { BaseCodeId = world.Code6205.Id }, "baseCodeId", "Tam kod 6204 ana kodunu gösteriyor; seçilen ana kod 6205.", null),
            "base code cannot be opened" => new(
                card with { CategoryId = world.Belts.Id, Designation = $"{world.PassiveProfile} 1100" }, "designation",
                $"Tam koddan okunan ana kod açılamadı: {world.PassiveProfile} profili pasif; yeni ana kodda kullanılamaz.",
                ("Kategori", world.Belts.Name), ("Tam kod", $"{world.PassiveProfile} 1100")) { Opens = true },

            "no category" => new(card with { CategoryId = null }, "categoryId", "Kategori seçin.", ("Kategori", ""))
            {
                Opens = true, CellMessage = "Yeni kartta kategori gerekli.",
            },
            "category unknown" => new(card with { CategoryId = Guid.NewGuid() }, "categoryId", "Kategori seçin.", ("Kategori", "Yok Böyle"))
            {
                Opens = true, CellMessage = "Kategori bulunamadı: 'Yok Böyle' (Tanımlar › Kategoriler'e ekleyin ya da yazımı düzeltin).",
            },

            // A file opens a brand nobody knows (S2), so it has no such row.
            "brand unknown" => new(card with { BrandId = Guid.NewGuid() }, "brandId", BrandMessage, null),
            "brand passive" => new(card with { BrandId = world.PassiveBrand.Id }, "brandId", BrandMessage, ("Marka", world.PassiveBrand.Name)) { Opens = true },
            "unit unknown" => new(card with { UnitId = Guid.NewGuid() }, "unitId", "Birim bulunamadı.", ("Birim", "Yok Böyle"))
            {
                Opens = true, CellMessage = "Birim bulunamadı: 'Yok Böyle' (Tanımlar › Birimler'e ekleyin ya da yazımı düzeltin).",
            },

            "price without currency" => new(card with { ListPrice = 5 }, "listPrice", PriceTogether, ("Liste fiyatı", "5")),
            "currency without price" => new(card with { Currency = "TRY" }, "listPrice", PriceTogether, ("Para birimi", "TRY")),
            "price below zero" => new(card with { ListPrice = -1, Currency = "TRY" }, "listPrice", PriceRange, ("Liste fiyatı", "-1"), ("Para birimi", "TRY")),
            "price too large" => new(
                card with { ListPrice = 100_000_000_000_000m, Currency = "TRY" }, "listPrice", PriceRange, ("Liste fiyatı", "100000000000000"), ("Para birimi", "TRY")),
            "currency unknown" => new(card with { ListPrice = 5, Currency = "GBP" }, "currency", "Para birimi TRY, USD, EUR olmalı.", ("Liste fiyatı", "5"), ("Para birimi", "gbp")),

            "supplier unknown" => new(card with { PreferredSupplierId = Guid.NewGuid() }, "preferredSupplierId", SupplierMessage, ("Tercih edilen tedarikçi", "C-999999"))
            {
                CellMessage = "Cari bulunamadı: 'C-999999' (Cariler'de bu kodla bir tedarikçi yok; cari açılmaz).",
            },
            "supplier is a customer" => new(
                card with { PreferredSupplierId = world.Customer.Id }, "preferredSupplierId", SupplierMessage, ("Tercih edilen tedarikçi", world.Customer.Code)),
            "supplier passive" => new(
                card with { PreferredSupplierId = world.PassiveSupplier.Id }, "preferredSupplierId", SupplierMessage, ("Tercih edilen tedarikçi", world.PassiveSupplier.Code)),

            "barcode too long" => new(card with { Barcodes = [new string('8', 51)] }, "barcodes", "Barkod en fazla 50 karakter olabilir.", ("Barkodlar", new string('8', 51))),

            // The file's list cell keeps one of two equal barcodes, as it does with one the card has.
            "barcode twice" => new(card with { Barcodes = ["AB-1", " ab-1 "] }, "barcodes", "\"ab-1\" barkodu birden çok kez yazılmış.", null),
            "too many barcodes" => new(
                card with { Barcodes = Many(21) }, "barcodes", "Bir kartta en çok 20 barkod olabilir.", ("Barkodlar", string.Join(';', Many(21)))),
            "barcode of another card" => new(
                card with { Barcodes = ["YENI-1", world.Barcode] }, "barcodes", $"\"{world.Barcode}\" barkodu başka bir kartta kayıtlı.", ("Barkodlar", $"YENI-1; {world.Barcode}")),

            // The screen says it as the other card has it, the file as it is written there (reported, SOLID-09 C8).
            "barcode of another card in other letters" => new(
                card with { Barcodes = [world.Barcode.ToLowerInvariant()] }, "barcodes", $"\"{world.Barcode}\" barkodu başka bir kartta kayıtlı.",
                ("Barkodlar", world.Barcode.ToLowerInvariant()))
            {
                FileMessage = $"\"{world.Barcode.ToLowerInvariant()}\" barkodu başka bir kartta kayıtlı.",
            },

            "alternative code blank" => new(
                card with { AltCodes = [new("-", AltCodeKind.Other)] }, "altCodes", "Alternatif kod gerekli ve en fazla 60 karakter olabilir.", ("Alternatif kodlar", "-")),
            "alternative code too long" => new(
                card with { AltCodes = [new(new string('7', 61), AltCodeKind.Other)] }, "altCodes", "Alternatif kod gerekli ve en fazla 60 karakter olabilir.",
                ("Alternatif kodlar", new string('7', 61))),
            "alternative code kind unknown" => new(
                card with { AltCodes = [new("X1", (AltCodeKind)9)] }, "altCodes",
                "Alternatif kod türü OEM, Eski kod, Tedarikçi kodu, İnç gösterimi ya da Diğer olmalı.", null),
            "too many alternative codes" => new(
                card with { AltCodes = [.. Many(51).Select(c => new AltCode(c, AltCodeKind.Other))] }, "altCodes", "Bir kartta en çok 50 alternatif kod olabilir.",
                ("Alternatif kodlar", string.Join(';', Many(51)))),

            // The file has no column for extra units and none for the levels (Min/maks has its own, see below).
            "extra unit is the base unit" => new(card with { Units = [new(card.UnitId, 2)] }, "units", "Temel birim ek birim olarak yazılamaz.", null),
            "extra unit factor zero" => new(card with { Units = [new(world.Box.Id, 0)] }, "units", "Birim katsayısı sıfırdan büyük bir sayı olmalı.", null),
            "extra unit factor too large" => new(card with { Units = [new(world.Box.Id, 1_000_000_000_000m)] }, "units", "Birim katsayısı sıfırdan büyük bir sayı olmalı.", null),
            "extra unit twice" => new(card with { Units = [new(world.Box.Id, 2), new(world.Box.Id, 3)] }, "units", "Aynı birim birden çok kez yazılmış.", null),
            "extra unit unknown" => new(card with { Units = [new(world.Box.Id, 2), new(Guid.NewGuid(), 3)] }, "units", "Ek birimlerden biri bulunamadı.", null),
            "too many extra units" => new(
                card with { Units = [.. Enumerable.Range(0, 11).Select(_ => new ProductUnit(Guid.NewGuid(), 2))] }, "units", "Bir kartta en çok 10 ek birim olabilir.", null),

            "minimum below zero" => new(card with { LocationLevels = [new(level, -1, 2)] }, "locationLevels", LevelMessage, null),
            "maximum too large" => new(card with { LocationLevels = [new(level, 1, 100_000_000_000_000m)] }, "locationLevels", LevelMessage, null),
            "minimum above maximum" => new(card with { LocationLevels = [new(level, 3, 2)] }, "locationLevels", "Min değeri maks değerinden büyük olamaz.", null),
            "location twice" => new(card with { LocationLevels = [new(level, 1, 2), new(level, 1, 3)] }, "locationLevels", "Bir lokasyon için birden çok min/maks yazılmış.", null),
            "location unknown" => new(card with { LocationLevels = [new(level, 1, 2), new(Guid.NewGuid(), 1, 2)] }, "locationLevels", "Lokasyon bulunamadı.", null),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };
    }

    private async Task<Bad> ChangeAsync(string name, World world)
    {
        var card = await world.Admin.CreateProductAsync(world.New("6206 ZZ") with { Units = [new(world.Box.Id, 12)] });
        if (name.StartsWith("stocked", StringComparison.Ordinal))
        {
            factory.Usage.Stocked[card.Id] = true;
        }

        var request = RequestOf(card);
        return name switch
        {
            "to a passive brand" => new(request with { BrandId = world.PassiveBrand.Id }, "brandId", BrandMessage, ("Marka", world.PassiveBrand.Name)) { Card = card },
            "to a passive supplier" => new(
                request with { PreferredSupplierId = world.PassiveSupplier.Id }, "preferredSupplierId", SupplierMessage, ("Tercih edilen tedarikçi", world.PassiveSupplier.Code)) { Card = card },
            "to the barcode of another card" => new(
                request with { Barcodes = [world.Barcode] }, "barcodes", $"\"{world.Barcode}\" barkodu başka bir kartta kayıtlı.", ("Barkodlar", world.Barcode)) { Card = card },
            "to a full code of another base code" => new(
                request with { Designation = "6207 ZZ" }, "baseCodeId", "Tam kod 6207 ana kodunu gösteriyor; seçilen ana kod 6206.", ("Tam kod", "6207 ZZ")) { Card = card },
            "stocked, to another unit" => new(
                request with { UnitId = world.Box.Id, Units = [] }, "unitId", ProductWriter.StockLockedMessage, ("Birim", world.Box.Name)) { Card = card },
            "stocked, to another tracking" => new(
                request with { TrackingType = TrackingType.Lot }, "trackingType", ProductWriter.StockLockedMessage, ("Takip tipi", "Lot")) { Card = card },
            "stocked, without its extra unit" => new(request with { Units = [] }, "units", ProductWriter.StockLockedMessage, null) { Card = card },
            "stocked, with another factor" => new(request with { Units = [new(world.Box.Id, 24)] }, "units", ProductWriter.StockLockedMessage, null) { Card = card },
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };
    }

    private async Task RefusedAlikeAsync(World world, Bad bad)
    {
        var before = await StateAsync();
        var expected = (bad.Field, bad.Message);

        using (var screen = bad.Card is { } changed
            ? await world.Admin.PutAsJsonAsync($"/api/products/{changed.Id}", bad.Request, Ct)
            : await world.Admin.PostAsJsonAsync("/api/products", bad.Request, Ct))
        {
            Assert.Equal(expected, await RefusalAsync(screen));
        }

        var card = new BulkCard(bad.Request, bad.Card?.Id);
        var said = bad.FileMessage ?? bad.Message;
        var found = await CheckedAsync(card);
        Assert.Equal((WriteStatus.Invalid, bad.Field, said), (found?.Status, found?.Field, found?.Message));
        var written = await WrittenAsync(card);
        Assert.Equal((WriteStatus.Invalid, bad.Field, said), (written?.Status, written?.Field, written?.Message));
        if (bad.Field == "locationLevels")
        {
            // The Min/maks template writes the levels alone.
            await using var scope = factory.Services.CreateAsyncScope();
            var writer = scope.ServiceProvider.GetRequiredService<ProductWriter>();
            foreach (var write in new[] { false, true })
            {
                var problem = Assert.Single(await writer.LevelsManyAsync([(world.Old.Id, bad.Request.LocationLevels!)], write, Ct));
                Assert.Equal(expected, (problem?.Field, problem?.Message));
            }
        }

        if (bad.Cells is { } cells)
        {
            var row = bad.Card is null ? Good(world, bad.Request.Designation, cells) : [("İç kod", bad.Card.InternalCode), .. cells];
            var report = await world.Admin.ImportAsync("urun-kartlari", ExcelTestData.Xlsx(Headers, Cells(row)), bad.Card is null ? "" : "&mode=update");
            RefusedRow(report, bad.CellMessage ?? said, bad.Field);
        }

        if (bad.Opens)
        {
            var row = Good(world, bad.Request.Designation, [("Miktar", "1"), ("Raf kodu", "AA01"), ("Lokasyon kodu", world.Branch.Code), .. bad.Cells!]);
            var report = await world.Admin.ImportAsync("acilis-stogu", ExcelTestData.Xlsx(OpeningHeaders, Cells(row, OpeningHeaders)));
            RefusedRow(report, bad.OpeningMessage ?? bad.CellMessage ?? bad.Message, bad.Field);
        }

        Assert.Equal(before, await StateAsync());
    }

    private static void RefusedRow(Otomasyon.SharedKernel.Excel.ImportReport report, string message, string field)
    {
        Assert.Equal((false, 1), (report.Committed, report.Invalid));
        var issue = Assert.Single(report.Issues);
        var column = field switch
        {
            "name" => "Ad",
            "trackingType" => "Takip tipi",
            "note" => "Not",
            "categoryId" => "Kategori",
            "brandId" => "Marka",
            "unitId" => "Birim",
            "listPrice" => "Liste fiyatı",
            "currency" => "Para birimi",
            "preferredSupplierId" => "Tercih edilen tedarikçi",
            "barcodes" => "Barkodlar",
            "altCodes" => "Alternatif kodlar",
            _ => "Tam kod",
        };
        Assert.Equal((column, message), (issue.Column, issue.Message));
    }

    /// <summary>The writer's check of one card, as a dry run makes it.</summary>
    private async Task<WriteError?> CheckedAsync(BulkCard card)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return Assert.Single(await scope.ServiceProvider.GetRequiredService<ProductWriter>().ValidateManyAsync([card], canSetPrice: true, null, Ct)).Error;
    }

    /// <summary>The write of one card without a dry run before it: what a part answers when something changed since the dry run.</summary>
    private async Task<WriteError?> WrittenAsync(BulkCard card)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return Assert.Single(await scope.ServiceProvider.GetRequiredService<ProductWriter>().WriteManyAsync([card], canSetPrice: true, Ct)).Error;
    }

    private sealed record State(int Cards, int BaseCodes, int Brands, int Numbers);

    /// <summary>What a refused card must leave as it was: the cards, the base codes, the brands and the internal codes given.</summary>
    private async Task<State> StateAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var numbers = await db.Database.SqlQuery<int>($"SELECT ISNULL(SUM(LastNumber), 0) AS [Value] FROM [catalog].[CategoryCounters]").SingleAsync(Ct);
        return new State(await db.Products.CountAsync(Ct), await db.BaseCodes.CountAsync(Ct), await db.Brands.CountAsync(Ct), numbers);
    }

    private static async Task<(string Field, string Message)> RefusalAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{(int)response.StatusCode}: {body}");
        using var problem = JsonDocument.Parse(body);
        var error = Assert.Single(problem.RootElement.GetProperty("errors").EnumerateObject());
        return (error.Name, Assert.Single(error.Value.EnumerateArray()).GetString()!);
    }

    private static (string Column, string Value)[] Good(World world, string designation, params (string Column, string Value)[] cells) =>
        [("Marka", world.Setup.Brand.Name), ("Kategori", world.Setup.Category.Name), ("Tam kod", designation), ("Birim", world.Setup.Unit.Name), .. cells];

    /// <summary>A file row with these cells; a column named twice takes the last.</summary>
    private static string[] Cells(params (string Column, string Value)[] cells) => Cells(cells, Headers);

    private static string[] Cells((string Column, string Value)[] cells, string[] headers) =>
        [.. headers.Select(header => cells.LastOrDefault(c => c.Column == header).Value ?? string.Empty)];

    private static string[] Many(int count) => [.. Enumerable.Range(1, count).Select(i => $"COK-{i}")];

    private static SaveProductRequest RequestOf(ProductSummary p) => new(
        p.CategoryId, p.BaseCodeId, p.BrandId, p.Designation, p.Name, p.UnitId, p.TrackingType, p.PreferredSupplierId, p.ListPrice, p.Currency, p.Note,
        p.IsActive, p.Barcodes, p.AltCodes, p.Units, p.LocationLevels, p.RowVersion);

    private sealed record World(
        HttpClient Admin, CatalogTestData.Setup Setup, CategorySummary Belts, string PassiveProfile, BranchInfo Branch, UnitSummary Box,
        BrandSummary PassiveBrand, PartySummary PassiveSupplier, PartySummary Customer, BaseCodeSummary Code6205, ProductSummary Old)
    {
        /// <summary>The barcode <see cref="Old"/> has.</summary>
        public string Barcode => Old.Barcodes[0];

        public SaveProductRequest New(string designation) => Setup.ProductRequest(designation);
    }

    /// <summary>What the bad cards name, and a card whose brand and supplier were made passive after it was opened.</summary>
    private async Task<World> WorldAsync()
    {
        var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var belts = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);
        var profile = new SaveBeltProfileRequest(CatalogTestData.NewProfileCode(), BeltKind.Narrow, BeltStructure.Plain, 20, 16, BeltLengthType.Lw, 60, 100);
        var made = await admin.CreateBeltProfileAsync(profile);
        var brand = await admin.CreateBrandAsync();
        var supplier = await admin.CreatePartyAsync(isSupplier: true);
        var branch = await admin.CreateBranchAsync();
        await InventoryTestData.CreateBinAsync(admin, branch.Id, "AA01");
        var old = await admin.CreateProductAsync(setup.ProductRequest("6210 ZZ") with
        {
            BrandId = brand.Id, PreferredSupplierId = supplier.Id, Barcodes = ["BRK-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()],
        });
        await PassiveAsync($"/api/belt-profiles/{made.Id}", profile with { IsActive = false });
        await PassiveAsync($"/api/brands/{brand.Id}", new SaveBrandRequest(brand.Name, IsActive: false));
        await PassiveAsync($"/api/parties/{supplier.Id}", new SavePartyRequest(supplier.Title, supplier.Kind, IsSupplier: true, IsActive: false));
        return new World(
            admin, setup, belts, profile.Code, branch, await admin.CreateUnitAsync(), brand, supplier, await admin.CreatePartyAsync(isSupplier: false),
            await admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest("6205", setup.Category.Id)), old);

        async Task PassiveAsync(string url, object body)
        {
            using var response = await admin.PutAsJsonAsync(url, body, Ct);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        }
    }
}
