using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.SharedKernel.Excel;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// "Dene" writes nothing (issue 13, fix round engine I-5) for the six templates the step-12 tests did not cover: a mixed
/// file (a changed existing record, a new one and a bad row) tried in update mode leaves every table and sequence as it
/// was. The other templates have their own such test.
/// </summary>
public sealed class DryRunWritesNothingTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    public static TheoryData<string> Templates => ["ana-kodlar", "min-maks", "sinif-iliskileri", "ana-kod-esleri", "kart-istisnalari", "esdeger-gruplari"];

    [Theory]
    [MemberData(nameof(Templates))]
    public async Task A_mixed_file_tried_in_update_mode_writes_nothing(string key)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (file, query) = await MixedFileAsync(admin, key);
        var before = await DatabaseSnapshot.TakeAsync(factory);

        var report = await admin.TryAsync(key, file, "&mode=update" + query);

        Assert.Empty(DatabaseSnapshot.Changed(before, await DatabaseSnapshot.TakeAsync(factory)));
        Assert.False(report.Committed);
        Assert.True(report.Invalid >= 1, report.Describe());
        Assert.True(report.Created >= 1, report.Describe());
        Assert.True(report.Updated >= 1 || key == "esdeger-gruplari", report.Describe());
    }

    /// <summary>
    /// Issue 14: the opening stock template has no update mode, so it has its own mixed file: a new brand, a new card, a
    /// new shelf, a row K1 refuses (the card was opened on the shelf before) and a bad quantity.
    /// </summary>
    [Fact]
    public async Task A_mixed_opening_stock_file_tried_writes_nothing()
    {
        string[] headers = ["Marka", "Kategori", "Tam kod", "Miktar", "Birim", "Muhafaza durumu", "Raf kodu", "Lokasyon kodu"];
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var card = await world.BearingAsync("6960");
        string[] Row(string brand, string designation, string quantity, string shelf, string condition = "") =>
            [brand, world.Bearings.CodePrefix, designation, quantity, world.Piece.Name, condition, shelf, world.Branch.Code];
        var written = await world.Admin.ImportAsync("acilis-stogu", ExcelTestData.Xlsx(headers, Row(world.Brand.Name, card.Designation, "1", "AA01")));
        Assert.Equal(1, written.Written);
        var file = ExcelTestData.Xlsx(
            headers,
            Row(CatalogTestData.NewName("Açılış Marka"), "6961 HV9", "1", "ZZ09"),
            Row(world.Brand.Name, "6962", "2", "ZZ09", "Kutulu"),
            Row(world.Brand.Name, card.Designation, "3", "AA01"),
            Row(world.Brand.Name, "6963", "0", "AA01"));
        var before = await DatabaseSnapshot.TakeAsync(factory);

        var report = await world.Admin.TryAsync("acilis-stogu", file);

        Assert.Empty(DatabaseSnapshot.Changed(before, await DatabaseSnapshot.TakeAsync(factory)));
        Assert.False(report.Committed);
        Assert.True((2, 2) == (report.Created, report.Invalid), report.Describe());
    }

    /// <summary>Seeds one existing record through the import itself, then gives a file that changes it, adds one and has a bad row.</summary>
    private static async Task<(byte[] File, string Query)> MixedFileAsync(HttpClient admin, string key)
    {
        switch (key)
        {
            case "ana-kodlar":
            {
                var category = await admin.CreateCategoryAsync(attributes: [new SaveAttributeRequest(null, "İç çap", "mm", AttributeValueType.Number, true, true)]);
                string[] headers = ["Kategori", "Ana kod", "İç çap (mm)"];
                var query = $"&categoryId={category.Id}";
                await admin.ImportAsync(key, ExcelTestData.Xlsx(headers, [category.Name, "6204", "20"]), query);
                return (ExcelTestData.Xlsx(headers, [category.Name, "6204", "21"], [category.Name, "6205", "25"], [category.Name, "6206", "otuz"]), query);
            }

            case "min-maks":
            {
                var setup = await admin.CreateSetupAsync();
                var first = await admin.CreateBranchAsync();
                var second = await admin.CreateBranchAsync();
                var card = await admin.CreateProductAsync(setup.ProductRequest("6207") with { LocationLevels = [new LocationLevel(first.Id, 2, 10)] });
                // A second card whose rows are all valid, so the plan sends it to the writer's dry-run path (NF-n4).
                var clean = await admin.CreateProductAsync(setup.ProductRequest("6307") with { LocationLevels = [new LocationLevel(first.Id, 2, 10)] });
                string[] headers = ["İç kod", "Marka", "Tam kod", "Lokasyon kodu", "Min", "Maks"];
                return (ExcelTestData.Xlsx(headers,
                    [card.InternalCode, "", "", first.Code, "3", "12"],
                    [card.InternalCode, "", "", second.Code, "1", "4"],
                    [card.InternalCode, "", "", "YOKBOYLE", "1", "2"],
                    [clean.InternalCode, "", "", first.Code, "4", "8"],
                    [clean.InternalCode, "", "", second.Code, "1", "3"]), string.Empty);
            }

            case "sinif-iliskileri":
            {
                var category = await admin.CreateCategoryAsync();
                var tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
                string[] affixHeaders = ["Kategori", "Konum", "Jeton", "Marka", "Sınıflar", "Etki", "Açıklama", "Aktif", "Kaynak", "Not"];
                await admin.ImportAsync("ek-kod-sozlugu", ExcelTestData.Xlsx(affixHeaders,
                    [category.Name, "Sonek", "RS", "", $"A{tag}", "Belirleyici", "", "", "", ""],
                    [category.Name, "Sonek", "RZ", "", $"B{tag}", "Belirleyici", "", "", "", ""],
                    [category.Name, "Sonek", "ZZ", "", $"C{tag}", "Belirleyici", "", "", "", ""]));
                string[] headers = ["Sınıf A", "Sınıf B", "Not"];
                await admin.ImportAsync(key, ExcelTestData.Xlsx(headers, [$"A{tag}", $"B{tag}", ""]));
                return (ExcelTestData.Xlsx(headers, [$"A{tag}", $"B{tag}", "Koşullu"], [$"A{tag}", $"C{tag}", ""], [$"A{tag}", "YOK-SINIF", ""]), string.Empty);
            }

            case "ana-kod-esleri":
            {
                var category = await admin.CreateCategoryAsync();
                string[] headers = ["Kategori", "Kimden", "Kime", "Tür", "Not"];
                await admin.ImportAsync(key, ExcelTestData.Xlsx(headers, [category.Name, "3206", "5206", "Tam", ""]));
                return (ExcelTestData.Xlsx(headers,
                    [category.Name, "3206", "5206", "Tam", "Not eklendi"],
                    [category.Name, "6804", "61804", "Tam", ""],
                    [category.Name, "1206", "1307", "Belki", ""]), string.Empty);
            }

            case "kart-istisnalari":
            {
                var setup = await admin.CreateSetupAsync();
                var a = await admin.CreateProductAsync(setup.ProductRequest("6208"));
                var b = await admin.CreateProductAsync(setup.ProductRequest("6208 ZZ"));
                var c = await admin.CreateProductAsync(setup.ProductRequest("6208 2RS"));
                string[] headers = ["Kart A İç kod", "Kart A Marka", "Kart A Tam kod", "Kart B İç kod", "Kart B Marka", "Kart B Tam kod", "Tür", "Not"];
                await admin.ImportAsync(key, ExcelTestData.Xlsx(headers, [a.InternalCode, "", "", b.InternalCode, "", "", "Eş yap", ""]));
                return (ExcelTestData.Xlsx(headers,
                    [a.InternalCode, "", "", b.InternalCode, "", "", "Eş yapma", ""],
                    [a.InternalCode, "", "", c.InternalCode, "", "", "Eş yap", ""],
                    [a.InternalCode, "", "", a.InternalCode, "", "", "Eş yap", ""]), string.Empty);
            }

            default:
            {
                var grease = await admin.PostAsync<CategorySummary>(
                    "/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Gres"), CatalogTestData.NewPrefix(), EquivalenceMode: EquivalenceMode.Manual));
                var setup = (await admin.CreateSetupAsync()) with { Category = grease };
                var first = await admin.CreateProductAsync(setup.ProductRequest("LGMT 3"));
                var second = await admin.CreateProductAsync(setup.ProductRequest("LGEP 2"));
                var third = await admin.CreateProductAsync(setup.ProductRequest("LGWA 2"));
                var name = CatalogTestData.NewName("Grup");
                string[] headers = ["Grup adı", "Üye (İç kod)", "Not"];
                await admin.ImportAsync(key, ExcelTestData.Xlsx(headers, [name, first.InternalCode, ""]));
                return (ExcelTestData.Xlsx(headers,
                    [name, second.InternalCode, ""],
                    [CatalogTestData.NewName("Yeni grup"), third.InternalCode, ""],
                    [name, "YOK-000001", ""]), string.Empty);
            }
        }
    }
}
