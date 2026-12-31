using System.Net;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Export, then import back unchanged (issue 13, acceptance 5 and 7): an exported file passes the dry run in update
/// mode with every row "Aynı" and nothing invalid.
/// </summary>
public sealed class ExcelRoundTripTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Belt_profiles_come_back_unchanged()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var a = CatalogTestData.NewProfileCode();
        var b = CatalogTestData.NewProfileCode();
        await admin.ImportAsync("kayis-profilleri", ExcelTestData.Xlsx(
            ["Kod", "Tür", "Yapı", "Üst genişlik", "Yükseklik", "Varsayılan uzunluk tipi", "Lw-Li farkı", "La-Li farkı", "Eş profiller", "Açıklama", "Aktif"],
            [a, "Klasik", "Düz", "12,7", "8", "Li", "30", "", b, "Deneme", "Evet"],
            [b, "Klasik", "Düz", "13", "8", "Li", "", "", "", "", ""]));

        await AssertRoundTripAsync(admin, "kayis-profilleri");
    }

    [Fact]
    public async Task Bins_parties_and_the_dictionary_come_back_unchanged()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await admin.CreateBranchAsync();
        await admin.ImportAsync("raflar", ExcelTestData.Xlsx(["Lokasyon kodu", "Raf kodu", "Not"], [branch.Code, "A1", "Üst"], [branch.Code, "A2", ""]));
        await admin.ImportAsync("cariler", ExcelTestData.Xlsx(
            ["Kod", "Unvan", "Tür", "Müşteri mi", "Aday", "Tedarikçi mi", "Vergi no", "Vergi dairesi", "Telefon", "E-posta", "Adres", "Aktif"],
            ["", "ÖRNEK RULMAN", "Firma", "Evet", "", "Hayır", "1234567890", "Kadıköy", "0216 555 00 00", "a@ornek.com", "İstanbul", "Evet"],
            ["", "DENEME KAYIŞ", "Firma", "Hayır", "", "Evet", "", "", "", "", "", ""],
            ["", "ADAY ZİNCİR", "Firma", "Hayır", "Evet", "Evet", "", "", "", "", "", ""]));
        var category = await admin.CreateCategoryAsync();
        await admin.ImportAsync("ek-kod-sozlugu", ExcelTestData.Xlsx(
            ["Kategori", "Konum", "Jeton", "Marka", "Sınıflar", "Etki", "Açıklama", "Aktif"],
            [category.Name, "Sonek", "ZZ", "", "KAPAK-2", "Belirleyici", "İki kapaklı", ""],
            [category.Name, "Sonek", "C3", "", "", "Nötr", "", "Hayır"]));

        await AssertRoundTripAsync(admin, $"raflar", $"?branchId={branch.Id}");
        await AssertRoundTripAsync(admin, "cariler");
        await AssertRoundTripAsync(admin, "ek-kod-sozlugu", $"?categoryId={category.Id}");
    }

    private static async Task AssertRoundTripAsync(HttpClient admin, string key, string filter = "")
    {
        using var response = await admin.GetAsync($"/api/excel/exports/{key}{filter}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var file = await response.Content.ReadAsByteArrayAsync(Ct);
        var rows = ExcelTestData.ReadSheet(file).Count - 1;

        var report = await admin.TryAsync(key, file, "&mode=update");

        Assert.True(rows > 0, key);
        Assert.True(report.Invalid == 0, $"{key}: {report.Describe()}");
        Assert.Equal((key, rows, 0, 0), (key, report.Unchanged, report.Created, report.Updated));
    }
}
