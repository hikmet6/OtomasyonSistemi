using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>The "Ürün kartları" Excel template (issue 13, step 8): keys, S1 modes, S2 brands, belt codes, the price column and the search index.</summary>
public sealed class ExcelProductImportTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string Key = "urun-kartlari";

    private static readonly string[] Headers =
        ["Marka", "Kategori", "Tam kod", "Ad", "Birim", "Takip tipi", "Barkodlar", "Alternatif kodlar", "Tercih edilen tedarikçi", "Liste fiyatı", "Para birimi", "Not", "Aktif", "İç kod"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_mixed_file_reports_every_bad_row_and_writes_nothing()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var known = await admin.CreateProductAsync(setup.ProductRequest("6204 2RS"));
        var file = ExcelTestData.Xlsx(Headers,
            Row(setup, "6205 ZZ"),
            Row(setup, "6204-2RS"),
            Row(setup, "6206", (4, "Yok Böyle Birim")),
            Row(setup, "6205-ZZ"),
            Row(setup, "6207", (1, "Yok Böyle Kategori")),
            Row(setup, "6208", (13, "ZZ-999999")),
            Row(setup, "6209", (5, "Bazen")));
        var before = await DatabaseSnapshot.TakeAsync(factory);

        var report = await admin.ImportAsync(Key, file);

        Assert.False(report.Committed);
        Assert.Empty(DatabaseSnapshot.Changed(before, await DatabaseSnapshot.TakeAsync(factory)));
        Assert.Equal((1, 1, 5), (report.Created, report.Unchanged, report.Invalid));
        Assert.Contains(report.Issues, i => i.Row == 4 && i.Column == "Birim" && i.Message.StartsWith("Birim bulunamadı: 'Yok Böyle Birim'", StringComparison.Ordinal));
        Assert.Contains(report.Issues, i => i.Row == 5 && i.Column == "Tam kod" && i.Message == "2. satırla aynı kayıt; her kayıt dosyada bir kez olmalı.");
        Assert.Contains(report.Issues, i => i.Row == 6 && i.Column == "Kategori");
        Assert.Contains(report.Issues, i => i.Row == 7 && i.Column == "İç kod");
        Assert.Contains(report.Issues, i => i.Row == 8 && i.Column == "Takip tipi");
        Assert.Equal(known.RowVersion, (await GetAsync(admin, known.Id)).RowVersion);
    }

    [Fact]
    public async Task One_card_named_by_its_internal_code_and_by_its_brand_and_full_code_is_one_row_too_many()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var card = await admin.CreateProductAsync(setup.ProductRequest("6308", "Eski ad"));
        var file = ExcelTestData.Xlsx(Headers,
            ["", "", "", "Birinci ad", "", "", "", "", "", "", "", "", "", card.InternalCode],
            [setup.Brand.Name, setup.Category.Name, "6308", "İkinci ad", setup.Unit.Name, "", "", "", "", "", "", "", "", ""]);

        var report = await admin.TryAsync(Key, file, "&mode=update");

        Assert.Equal(1, report.Invalid);
        Assert.Contains(report.Issues, i => i.Row == 3 && i.Message.StartsWith("2. satırla aynı", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_new_brand_is_listed_by_the_dry_run_and_opened_by_the_write_and_the_search_finds_the_cards()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var brand = CatalogTestData.NewName("Yeni Marka");
        var code = (70_000 + Random.Shared.Next(9_999)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var file = ExcelTestData.Xlsx(Headers,
            Row(setup, $"{code} 2RS", (0, brand), (6, "8691111111111; 8691111111112"), (9, "125,5"), (10, "try")),
            Row(setup, $"{code}-ZZ", (0, brand.ToUpperInvariant()), (3, "Kapaklı"), (12, "Hayır")),
            Row(setup, $"{code} C3"));

        var dry = await admin.TryAsync(Key, file);
        Assert.True(dry.Invalid == 0, dry.Describe());
        Assert.Contains($"1 yeni marka açılacak: {brand}.", dry.Notes);
        Assert.Contains(dry.Notes, n => n.StartsWith("1 yeni ana kod açılacak", StringComparison.Ordinal));
        Assert.DoesNotContain((await admin.GetFromJsonAsync<List<BrandSummary>>("/api/brands", Ct))!, b => b.Name == brand);

        var written = await admin.ImportAsync(Key, file);

        Assert.True(written.Committed, written.Describe());
        Assert.Equal(3, written.Created);
        var opened = (await admin.GetFromJsonAsync<List<BrandSummary>>("/api/brands", Ct))!.Single(b => b.Name == brand);
        var cards = (await admin.GetFromJsonAsync<List<ProductSummary>>($"/api/products?q={code}", Ct))!;
        Assert.Equal(3, cards.Count);
        var first = cards.Single(c => c.Designation == $"{code} 2RS");
        Assert.Equal((opened.Id, 125.5m, "TRY"), (first.BrandId, first.ListPrice!.Value, first.Currency!));
        Assert.Equal(["8691111111111", "8691111111112"], first.Barcodes.Order());
        Assert.False(cards.Single(c => c.Designation == $"{code}-ZZ").IsActive);
        Assert.Equal(opened.Id, cards.Single(c => c.Designation == $"{code}-ZZ").BrandId);
        Assert.Single(cards.Select(c => c.BaseCodeId).Distinct());
        var search = await admin.GetStringAsync($"/api/search?q={code}", Ct);
        Assert.Contains(first.Id.ToString(), search, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_update_writes_filled_cells_only_and_add_only_mode_leaves_the_card_alone()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var card = await admin.CreateProductAsync(setup.ProductRequest("NJ 205", "Eski ad") with { Note = "Kalsın", Barcodes = ["8692222222221"] });
        var byKey = ExcelTestData.Xlsx(Headers, [setup.Brand.Name, "", "NJ205", "Yeni ad", "", "", "8692222222222", "", "", "", "", "", "", ""]);

        var addOnly = await admin.ImportAsync(Key, byKey);
        Assert.Equal((0, 0, 1), (addOnly.Created, addOnly.Updated, addOnly.Unchanged));
        Assert.Equal(card.RowVersion, (await GetAsync(admin, card.Id)).RowVersion);

        var update = await admin.ImportAsync(Key, byKey, "&mode=update");
        Assert.Equal(1, update.Updated);
        Assert.Contains(update.Notes, n => n.StartsWith("Güncelleme son yazan kazanır", StringComparison.Ordinal));
        var after = await GetAsync(admin, card.Id);
        Assert.Equal(("NJ 205", "Yeni ad", "Kalsın", card.InternalCode), (after.Designation, after.Name, after.Note!, after.InternalCode));
        Assert.Equal(["8692222222221", "8692222222222"], after.Barcodes.Order());

        var byInternalCode = ExcelTestData.Xlsx(Headers, ["", "", "", "", "", "", "", "", "", "", "", "Excel notu", "Hayır", card.InternalCode.ToLowerInvariant()]);
        var second = await admin.ImportAsync(Key, byInternalCode, "&mode=update");
        Assert.True(second.Committed, second.Describe());
        var last = await GetAsync(admin, card.Id);
        Assert.Equal(("Yeni ad", "Excel notu", false), (last.Name, last.Note!, last.IsActive));

        var again = await admin.ImportAsync(Key, byInternalCode, "&mode=update");
        Assert.Equal((0, 1), (again.Updated, again.Unchanged));
    }

    [Fact]
    public async Task In_a_belt_category_two_spellings_of_one_belt_are_one_card()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        using (var load = await admin.PostAsync("/api/belt-profiles/load-defaults", null, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, load.StatusCode);
        }

        var setup = await admin.CreateSetupAsync();
        var belts = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);
        await admin.CreateProductAsync(setup.ProductRequest("SPC 5300 Lw") with { CategoryId = belts.Id });
        string[] row = [setup.Brand.Name, belts.Name, "SPC5300", "", setup.Unit.Name, "", "", "", "", "", "", "", "", ""];

        var report = await admin.TryAsync(Key, ExcelTestData.Xlsx(Headers, row, [.. row[..2], "spc-5300 lw", .. row[3..]]));

        Assert.Equal(1, report.Unchanged);
        Assert.Contains(report.Issues, i => i.Row == 3 && i.Message == "2. satırla aynı kayıt; her kayıt dosyada bir kez olmalı.");
    }

    [Fact]
    public async Task Without_the_price_permission_the_price_columns_are_ignored_with_a_warning()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var (_, user) = await factory.SignedInWithAsync(admin, "kart-ice", CatalogPermissions.ProductsImport);
        using var client = user;
        var file = ExcelTestData.Xlsx(Headers, Row(setup, "51105", (9, "99"), (10, "USD")));

        var report = await client.ImportAsync(Key, file);

        Assert.True(report.Committed, report.Describe());
        Assert.Contains("Liste fiyatı ve para birimi sütunları yok sayıldı: fiyat görme izniniz yok.", report.Warnings);
        var card = (await admin.GetFromJsonAsync<List<ProductSummary>>("/api/products?q=51105", Ct))!.Single(c => c.BrandId == setup.Brand.Id);
        Assert.Null(card.ListPrice);
    }

    private static string[] Row(CatalogTestData.Setup setup, string designation, params (int Index, string Value)[] cells)
    {
        string[] row = [setup.Brand.Name, setup.Category.Name, designation, "", setup.Unit.Name, "", "", "", "", "", "", "", "", ""];
        foreach (var (index, value) in cells)
        {
            row[index] = value;
        }

        return row;
    }

    private static async Task<ProductSummary> GetAsync(HttpClient admin, Guid id) =>
        (await admin.GetFromJsonAsync<ProductSummary>($"/api/products/{id}", Ct))!;
}
