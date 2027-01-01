using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel.Excel;

namespace Otomasyon.IntegrationTests;

/// <summary>"Excel'e aktar" (issue 13, step 11): every list, both permissions, hidden columns, the screen's filters.</summary>
public sealed class ExcelExportTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    /// <summary>Each list with its export and view permission.</summary>
    public static readonly (string Key, string Export, string View)[] Sources =
    [
        ("urun-kartlari", CatalogPermissions.ProductsExport, CatalogPermissions.ProductsView),
        ("min-maks", CatalogPermissions.ProductsExport, CatalogPermissions.ProductsView),
        ("ana-kodlar", CatalogPermissions.ProductsExport, CatalogPermissions.ProductsView),
        ("kategoriler", CatalogPermissions.DefinitionsExport, CatalogPermissions.ProductsView),
        ("markalar", CatalogPermissions.DefinitionsExport, CatalogPermissions.ProductsView),
        ("birimler", CatalogPermissions.DefinitionsExport, CatalogPermissions.ProductsView),
        ("kayis-profilleri", CatalogPermissions.DefinitionsExport, CatalogPermissions.ProductsView),
        ("ek-kod-sozlugu", CatalogPermissions.EquivalenceExport, CatalogPermissions.EquivalenceView),
        ("sinif-iliskileri", CatalogPermissions.EquivalenceExport, CatalogPermissions.EquivalenceView),
        ("ana-kod-esleri", CatalogPermissions.EquivalenceExport, CatalogPermissions.EquivalenceView),
        ("tanimsiz-ekler", CatalogPermissions.EquivalenceExport, CatalogPermissions.EquivalenceView),
        ("kart-istisnalari", CatalogPermissions.EquivalenceExceptionsExport, CatalogPermissions.EquivalenceView),
        ("esdeger-gruplari", CatalogPermissions.EquivalenceExceptionsExport, CatalogPermissions.EquivalenceView),
        ("cariler", PartiesPermissions.PartiesExport, PartiesPermissions.PartiesView),
        ("teklifler", CrmPermissions.QuotesExport, CrmPermissions.QuotesView),
        ("lokasyonlar", InventoryPermissions.BinsExport, OrganizationPermissions.BranchesView),
        ("raflar", InventoryPermissions.BinsExport, InventoryPermissions.BinsView),
        ("siparisler", InventoryPermissions.BinsExport, InventoryPermissions.ReservationsView),
        ("sayimlar", InventoryPermissions.BinsExport, InventoryPermissions.CountsView),
        ("tam-sayim", InventoryPermissions.BinsExport, InventoryPermissions.CountsView),
        ("sayim-farklari", InventoryPermissions.BinsExport, InventoryPermissions.CountsDifferences),
        ("bulunamayanlar", InventoryPermissions.BinsExport, InventoryPermissions.CountsDifferences),
        ("muhafaza-durumlari", InventoryPermissions.BinsExport, InventoryPermissions.StockView),
        ("gerekceler", InventoryPermissions.BinsExport, InventoryPermissions.StockView),
        ("hareketler", InventoryPermissions.MovementsExport, InventoryPermissions.MovementsView),
        ("hareket-satirlari", InventoryPermissions.MovementsExport, InventoryPermissions.MovementsView),
        ("musteri-urun-satislari", InventoryPermissions.MovementsExport, InventoryPermissions.MovementsView),
        ("urun-musteri-satislari", InventoryPermissions.MovementsExport, InventoryPermissions.MovementsView),
        ("esdeger-satislari", InventoryPermissions.MovementsExport, InventoryPermissions.MovementsView),
        ("stok-durumu", InventoryPermissions.StockExport, InventoryPermissions.StockView),
        ("stok-bakiyeleri", InventoryPermissions.StockExport, InventoryPermissions.StockView),
        ("raf-icerigi", InventoryPermissions.StockExport, InventoryPermissions.StockView),
        ("hareketsiz-stok", InventoryPermissions.StockExport, InventoryPermissions.StockView),
        ("acik-muhafaza", InventoryPermissions.StockExport, InventoryPermissions.StockView),
        ("suresi-dolan-ayirmalar", InventoryPermissions.BinsExport, InventoryPermissions.ReservationsView),
        ("alim-onerisi", InventoryPermissions.PurchaseSuggestionExport, InventoryPermissions.PurchaseSuggestionView),
        ("mal-kabuller", InventoryPermissions.ReceivingExport, InventoryPermissions.ReceivingView),
        ("mal-kabul-kalemleri", InventoryPermissions.ReceivingExport, InventoryPermissions.ReceivingView),
        ("uyusmazliklar", InventoryPermissions.ReceivingExport, InventoryPermissions.ReceivingView),
        ("raflama-listeleri", PutawayPermissions.Export, PutawayPermissions.View),
        ("raflama-satirlari", PutawayPermissions.Export, PutawayPermissions.View),
        ("toplama-listeleri", PickListPermissions.Export, PickListPermissions.View),
        ("toplama-satirlari", PickListPermissions.Export, PickListPermissions.View),
        ("gidecekler", PickListPermissions.Export, InventoryPermissions.ReservationsView),
        ("rafa-geri-al", PickListPermissions.Export, InventoryPermissions.ReservationsView),
        ("teslim-fisleri", DeliveryNotePermissions.Export, DeliveryNotePermissions.View),
        ("transferler", TransferPermissions.Export, TransferPermissions.View),
        ("transfer-satirlari", TransferPermissions.Export, TransferPermissions.View),
        ("min-alti-maks-ustu", InventoryPermissions.StockExport, InventoryPermissions.StockView),
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_list_exports_with_both_permissions_and_neither_alone_is_enough()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var listed = (await admin.GetFromJsonAsync<List<ExportInfo>>("/api/excel/exports", Ct))!;
        Assert.Equal(Sources.Select(s => s.Key).Order(StringComparer.Ordinal), listed.Select(s => s.Key).Order(StringComparer.Ordinal));

        var (_, nothing) = await factory.SignedInWithAsync(admin, "disa-hicbir");
        var (_, exportOnly) = await factory.SignedInWithAsync(admin, "disa-yalniz-export", [.. Sources.Select(s => s.Export).Distinct()]);
        var (_, viewOnly) = await factory.SignedInWithAsync(admin, "disa-yalniz-gor", [.. Sources.Select(s => s.View).Distinct()]);
        foreach (var (key, export, view) in Sources)
        {
            using var file = await admin.GetAsync($"/api/excel/exports/{key}", Ct);
            Assert.True(file.StatusCode == HttpStatusCode.OK, $"{key}: {file.StatusCode} {await file.Content.ReadAsStringAsync(Ct)}");
            Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", file.Content.Headers.ContentType!.MediaType);
            Assert.NotEmpty(ExcelTestData.ReadSheet(await file.Content.ReadAsByteArrayAsync(Ct))[0]);

            foreach (var client in new[] { nothing, exportOnly, viewOnly })
            {
                using var refused = await client.GetAsync($"/api/excel/exports/{key}", Ct);
                Assert.True(refused.StatusCode == HttpStatusCode.Forbidden, $"{key}: {refused.StatusCode}");
            }

            var (_, both) = await factory.SignedInWithAsync(admin, $"disa-{key}", export, view);
            using var allowed = await both.GetAsync($"/api/excel/exports/{key}", Ct);
            Assert.True(allowed.StatusCode == HttpStatusCode.OK, $"{key}: {allowed.StatusCode}");
        }

        using var unknown = await admin.GetAsync("/api/excel/exports/yok-boyle", Ct);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Price_and_kvkk_columns_are_not_in_the_file_without_their_permission()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, cards) = await factory.SignedInWithAsync(admin, "disa-fiyatsiz", CatalogPermissions.ProductsExport, CatalogPermissions.ProductsView);
        var (_, parties) = await factory.SignedInWithAsync(admin, "disa-kvkk", PartiesPermissions.PartiesExport, PartiesPermissions.PartiesView);

        var withPrice = await HeadersAsync(admin, "urun-kartlari");
        var withoutPrice = await HeadersAsync(cards, "urun-kartlari");
        var withDetails = await HeadersAsync(admin, "cariler");
        var withoutDetails = await HeadersAsync(parties, "cariler");

        Assert.Contains("Liste fiyatı", withPrice);
        Assert.Contains("Para birimi", withPrice);
        Assert.Equal(withPrice.Except(["Liste fiyatı", "Para birimi"]), withoutPrice);
        Assert.Contains("Vergi no", withDetails);
        Assert.Equal(withDetails.Except(["Vergi no", "Vergi dairesi", "Telefon", "E-posta", "Adres"]), withoutDetails);
    }

    [Fact]
    public async Task The_screen_filter_filters_the_export_text_stays_text_and_the_file_is_named_by_day()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        await admin.CreateProductAsync(setup.ProductRequest("6204", "=1+1"));
        await admin.CreateProductAsync(setup.ProductRequest("6205"));
        await admin.CreateProductAsync(setup.ProductRequest("0012"));
        await admin.CreateProductAsync((await admin.CreateSetupAsync()).ProductRequest("6206"));

        var screen = (await admin.GetFromJsonAsync<List<ProductSummary>>($"/api/products?brandId={setup.Brand.Id}", Ct))!;
        using var response = await admin.GetAsync($"/api/excel/exports/urun-kartlari?brandId={setup.Brand.Id}", Ct);
        var rows = ExcelTestData.ReadSheet(await response.Content.ReadAsByteArrayAsync(Ct));

        Assert.Equal(screen.Count, rows.Count - 1);
        Assert.Equal(3, screen.Count);
        var name = Array.IndexOf(rows[0], "Ad");
        var designation = Array.IndexOf(rows[0], "Tam kod");
        Assert.Contains(rows, r => r[name] == "=1+1");
        Assert.Contains(rows, r => r[designation] == "0012");
        var fileName = response.Content.Headers.ContentDisposition!.FileNameStar;
        Assert.Matches(@"^Ürün kartları \d{4}-\d{2}-\d{2}\.xlsx$", fileName);
    }

    [Fact]
    public async Task A_filter_the_screen_refuses_refuses_the_export_instead_of_an_empty_or_whole_file()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await StockWorld.CreateAsync(factory, true, "A01"); // the shelves are read by location: without one no filter of theirs is

        foreach (var (url, field) in new[]
        {
            ("cariler?role=hepsi", "role"), ("cariler?q=a", "q"), ("urun-kartlari?brandId=SKF", "brandId"),
            ("urun-kartlari?parseStatus=7", "parseStatus"), ("ana-kodlar?min=on", "min"), ("raflar?isActive=evet", "isActive"),
            ("sayim-farklari?from=09.12.2026", "from"), ("bulunamayanlar?state=belki", "state"), ("alim-onerisi?sort=hepsi", "sort"),
        })
        {
            using var response = await admin.GetAsync($"/api/excel/exports/{url}", Ct);
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{url}: {response.StatusCode}");
            var problem = await response.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ValidationProblemDetails>(Ct);
            Assert.True(problem!.Errors.ContainsKey(field), $"{url}: {string.Join(",", problem.Errors.Keys)}");
        }
    }

    [Fact]
    public async Task A_party_manager_without_the_details_key_gets_the_kvkk_columns_as_on_the_screen()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, manager) = await factory.SignedInWithAsync(
            admin, "disa-cari-yonetici", PartiesPermissions.PartiesExport, PartiesPermissions.PartiesView, PartiesPermissions.PartiesManage);

        Assert.Contains("Vergi no", await HeadersAsync(manager, "cariler"));
    }

    [Fact]
    public async Task The_query_a_page_builds_reaches_its_export_shelves_of_one_location_and_one_letter()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A01", "A-02", "AB01", "B01");
        await StockWorld.CreateAsync(factory, true, "A03");
        using var admin = await factory.SignedInAsAdministratorAsync();

        // The Raflar page's "Excel'e aktar": the chosen location, the search box, "Pasifleri göster" off, the letter A.
        var query = Otomasyon.Web.Ui.Excel.ExcelQuery.Of(("branchId", world.Branch.Id), ("q", " "), ("isActive", true), ("prefix", "A"));
        using var response = await admin.GetAsync($"/api/excel/exports/raflar?{query}", Ct);
        var rows = ExcelTestData.ReadSheet(await response.Content.ReadAsByteArrayAsync(Ct));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["A-02", "A01"], rows.Skip(1).Select(r => r[1]).Order(StringComparer.Ordinal));
        Assert.All(rows.Skip(1), r => Assert.Equal(world.Branch.Code, r[0]));
        Assert.Null(Otomasyon.Web.Ui.Excel.ExcelQuery.Of(("q", null), ("brandId", (Guid?)null)));
        Assert.Equal("q=6204%202RS&parseStatus=Ambiguous&min=1.5",
            Otomasyon.Web.Ui.Excel.ExcelQuery.Of(("q", " 6204 2RS "), ("parseStatus", ParseStatus.Ambiguous), ("min", 1.5m)));
    }

    [Fact]
    public async Task A_category_whose_name_two_categories_share_is_exported_by_its_prefix_and_reads_back()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var shared = CatalogTestData.NewName("Diğer");
        var first = await admin.PostAsync<CategorySummary>("/api/categories", new SaveCategoryRequest(shared, CatalogTestData.NewPrefix(), setup.Category.Id));
        await admin.PostAsync<CategorySummary>("/api/categories", new SaveCategoryRequest(shared, CatalogTestData.NewPrefix(), (await admin.CreateCategoryAsync()).Id));
        await admin.CreateProductAsync(setup.ProductRequest("6301") with { CategoryId = first.Id });
        await admin.CreateProductAsync(setup.ProductRequest("6302"));

        var rows = ExcelTestData.ReadSheet(await admin.GetByteArrayAsync($"/api/excel/exports/urun-kartlari?brandId={setup.Brand.Id}", Ct));
        var category = Array.IndexOf(rows[0], "Kategori");
        var back = await admin.TryAsync("urun-kartlari", ExcelTestData.Xlsx(rows[0], [.. rows.Skip(1)]), "&mode=update");

        var written = rows.Skip(1).Select(r => r[category]).ToList();
        Assert.Contains(first.CodePrefix, written);
        Assert.Contains(setup.Category.Name, written);
        Assert.Equal(0, back.Invalid);
        Assert.Equal(2, back.Unchanged);
    }

    [Fact]
    public async Task Base_codes_export_the_columns_of_their_category_and_only_the_base_ones_without_a_known_category()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync(attributes:
        [
            new SaveAttributeRequest(null, "İç çap", "mm", AttributeValueType.Number, true, true),
            new SaveAttributeRequest(null, "Kafes", null, AttributeValueType.Text, false, false),
        ]);
        var belts = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);

        Assert.Equal(["Kategori", "Ana kod", "İç çap (mm)", "Kafes"], await HeadersAsync(admin, $"ana-kodlar?categoryId={category.Id}"));
        Assert.Equal(["Kategori", "Ana kod"], await HeadersAsync(admin, $"ana-kodlar?categoryId={belts.Id}"));
        Assert.Equal(["Kategori", "Ana kod"], await HeadersAsync(admin, $"ana-kodlar?categoryId={Guid.NewGuid()}"));
        Assert.Equal(["Kategori", "Ana kod"], await HeadersAsync(admin, "ana-kodlar"));
    }

    private static async Task<string[]> HeadersAsync(HttpClient client, string key)
    {
        using var response = await client.GetAsync($"/api/excel/exports/{key}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return ExcelTestData.ReadSheet(await response.Content.ReadAsByteArrayAsync(Ct))[0];
    }
}
