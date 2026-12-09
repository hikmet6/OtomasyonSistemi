using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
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
        ("ana-kodlar", CatalogPermissions.DefinitionsExport, CatalogPermissions.ProductsView),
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
        ("lokasyonlar", InventoryPermissions.BinsExport, OrganizationPermissions.BranchesView),
        ("raflar", InventoryPermissions.BinsExport, InventoryPermissions.BinsView),
        ("ayirmalar", InventoryPermissions.BinsExport, InventoryPermissions.ReservationsView),
        ("sayimlar", InventoryPermissions.BinsExport, InventoryPermissions.CountsView),
        ("sayim-farklari", InventoryPermissions.BinsExport, InventoryPermissions.CountsDifferences),
        ("muhafaza-durumlari", InventoryPermissions.BinsExport, InventoryPermissions.StockView),
        ("gerekceler", InventoryPermissions.BinsExport, InventoryPermissions.StockView),
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_list_exports_with_both_permissions_and_neither_alone_is_enough()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var listed = (await admin.GetFromJsonAsync<List<ExportSourceInfo>>("/api/excel/exports", Ct))!;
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

    private static async Task<string[]> HeadersAsync(HttpClient client, string key)
    {
        using var response = await client.GetAsync($"/api/excel/exports/{key}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return ExcelTestData.ReadSheet(await response.Content.ReadAsByteArrayAsync(Ct))[0];
    }
}
