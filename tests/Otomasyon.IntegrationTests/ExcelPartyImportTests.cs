using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>The "Cariler" Excel template (issue 13, step 5): new cards, updates of filled cells, KVKK columns.</summary>
public sealed class ExcelPartyImportTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string ValidVkn = "1111111114";

    private static readonly string[] Headers =
        ["Kod", "Unvan", "Tür", "Müşteri mi", "Tedarikçi mi", "Vergi no", "Vergi dairesi", "Telefon", "E-posta", "Adres", "Aktif"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task New_cards_take_the_next_codes_and_the_dry_run_takes_none()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var file = ExcelTestData.Xlsx(Headers,
            ["", "Excel Rulman A.Ş.", "Firma", "Evet", "", ValidVkn, "Kadıköy", "0216 555 00 00", "a@ornek.com", "İstanbul", ""],
            ["", "Excel Kayış Ltd.", "", "", "Evet", "", "", "", "", "", "Hayır"],
            ["", "Ne müşteri ne tedarikçi", "", "Hayır", "Hayır", "", "", "", "", "", ""]);
        var before = await DatabaseSnapshot.TakeAsync(factory);

        var dry = await admin.TryAsync("cariler", file);
        Assert.Empty(DatabaseSnapshot.Changed(before, await DatabaseSnapshot.TakeAsync(factory)));
        Assert.Equal(3, dry.Created);

        var written = await admin.ImportAsync("cariler", file);

        Assert.Equal(3, written.Created);
        var cards = await CardsAsync(admin, "Excel");
        var rulman = cards.Single(c => c.Title == "Excel Rulman A.Ş.");
        Assert.Matches("^C-\\d{6}$", rulman.Code);
        Assert.True(rulman.IsCustomer);
        Assert.Equal(ValidVkn, rulman.TaxNumber);
        var kayis = cards.Single(c => c.Title == "Excel Kayış Ltd.");
        Assert.True(kayis.IsSupplier);
        Assert.False(kayis.IsActive);
    }

    [Fact]
    public async Task An_update_writes_filled_cells_only_and_add_only_mode_leaves_known_cards_alone()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var card = await CreateAsync(admin, new SavePartyRequest("Eski Unvan", PartyKind.Company, ValidVkn, "Kadıköy", "0216", IsCustomer: true));
        var file = ExcelTestData.Xlsx(Headers, [card.Code, "Yeni Unvan", "", "", "", "", "", "", "", "", ""]);

        var addOnly = await admin.ImportAsync("cariler", file);
        Assert.Equal((0, 0, 1), (addOnly.Created, addOnly.Updated, addOnly.Unchanged));
        Assert.Equal("Eski Unvan", (await GetAsync(admin, card.Id)).Title);

        var update = await admin.ImportAsync("cariler", file, "&mode=update");
        Assert.Equal(1, update.Updated);
        var after = await GetAsync(admin, card.Id);
        Assert.Equal("Yeni Unvan", after.Title);
        Assert.Equal(ValidVkn, after.TaxNumber);
        Assert.Equal("Kadıköy", after.TaxOffice);
        Assert.True(after.IsCustomer);

        var same = await admin.TryAsync("cariler", file, "&mode=update");
        Assert.Equal(1, same.Unchanged);
    }

    [Fact]
    public async Task A_code_twice_an_unknown_code_and_a_bad_tax_number_are_invalid_rows()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var card = await CreateAsync(admin, new SavePartyRequest("Kod Tekrar", PartyKind.Company));

        var report = await admin.TryAsync("cariler", ExcelTestData.Xlsx(Headers,
            [card.Code, "", "", "", "", "", "", "", "", "", ""],
            [card.Code.ToLowerInvariant(), "", "", "", "", "", "", "", "", "", ""],
            ["C-999999", "Yok", "", "", "", "", "", "", "", "", ""],
            ["", "Kötü VKN", "Firma", "", "", "1111111115", "", "", "", "", ""],
            ["", "", "", "", "", "", "", "", "", "", "Belki"]), "&mode=update");

        Assert.Equal(4, report.Invalid);
        Assert.Equal("2. satırla aynı kayıt; her kayıt dosyada bir kez olmalı.", report.Issues.Single(i => i.Row == 3).Message);
        Assert.StartsWith("Cari bulunamadı: 'C-999999'", report.Issues.Single(i => i.Row == 4).Message, StringComparison.Ordinal);
        Assert.Equal(("Vergi no", "VKN geçerli değil: kontrol hanesi tutmuyor."), (report.Issues.Single(i => i.Row == 5).Column, report.Issues.Single(i => i.Row == 5).Message));
        Assert.Equal("Aktif", report.Issues.Single(i => i.Row == 6).Column);
    }

    [Fact]
    public async Task Without_the_details_permission_the_personal_columns_are_ignored_with_a_warning()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var card = await CreateAsync(admin, new SavePartyRequest("Gizli Veri", PartyKind.Company, ValidVkn, Phone: "0216 111"));
        var (_, user) = await factory.SignedInWithAsync(admin, "cari-ice", PartiesPermissions.PartiesImport);
        var file = ExcelTestData.Xlsx(Headers,
            [card.Code, "Gizli Veri 2", "", "", "", "", "", "0216 999", "", "", ""],
            ["", "Yeni Gizli", "", "", "", ValidVkn, "", "0532", "", "", ""]);

        var report = await user.ImportAsync("cariler", file, "&mode=update");

        Assert.Contains(ExcelImportTexts.PartyPersonalIgnored, report.Warnings);
        Assert.Equal((1, 1), (report.Created, report.Updated));
        var updated = await GetAsync(admin, card.Id);
        Assert.Equal("Gizli Veri 2", updated.Title);
        Assert.Equal("0216 111", updated.Phone);
        var created = (await CardsAsync(admin, "Yeni Gizli")).Single();
        Assert.Null(created.TaxNumber);
    }

    private static async Task<PartySummary> CreateAsync(HttpClient admin, SavePartyRequest request)
    {
        using var response = await admin.PostAsJsonAsync("/api/parties", request, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PartySummary>(Ct))!;
    }

    private static async Task<PartySummary> GetAsync(HttpClient admin, Guid id) =>
        (await admin.GetFromJsonAsync<PartySummary>($"/api/parties/{id}", Ct))!;

    private static async Task<List<PartySummary>> CardsAsync(HttpClient admin, string q)
    {
        var items = (await admin.GetFromJsonAsync<List<PartyListItem>>($"/api/parties?q={Uri.EscapeDataString(q)}", Ct))!;
        return [.. await Task.WhenAll(items.Select(item => GetAsync(admin, item.Id)))];
    }
}

/// <summary>Messages the import tests compare against.</summary>
internal static class ExcelImportTexts
{
    public const string PartyPersonalIgnored =
        "Vergi no, vergi dairesi, telefon, e-posta ve adres sütunları yok sayıldı: cari detaylarını görme izniniz yok (KVKK). Kayıtlı değerler korunur.";
}
