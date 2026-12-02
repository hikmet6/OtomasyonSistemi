using System.Net.Http.Json;
using System.Text.Json;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A party's tax number, tax office, phone, e-mail and address are personal data (KVKK): only holders of
/// <see cref="PartiesPermissions.PartiesDetails"/> or <see cref="PartiesPermissions.PartiesManage"/> see them or search by them.
/// </summary>
public sealed class PartyDetailsTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string ValidVkn = "1111111114";
    private const string Phone = "0216 444 12 34";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_viewer_without_the_details_permission_sees_no_tax_number_phone_or_address_anywhere()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = await CreateAsync(admin, "Gizli Detay Rulman");
        var (_, viewer) = await factory.SignedInWithAsync(admin, "cari.depocu", PartiesPermissions.PartiesView);
        using var viewerClient = viewer;

        var listed = await RowAsync(viewer, "/api/parties", party.Id);
        var searched = await RowAsync(viewer, "/api/parties?q=gizli%20detay", party.Id);
        var card = await viewer.GetFromJsonAsync<PartySummary>($"/api/parties/{party.Id}", Ct);

        foreach (var row in new[] { listed, searched })
        {
            Assert.Equal("Gizli Detay Rulman", row.GetProperty("title").GetString());
            Assert.Equal(party.Code, row.GetProperty("code").GetString());
            Assert.True(row.GetProperty("isSupplier").GetBoolean());
            Assert.False(row.TryGetProperty("taxOffice", out _));
            Assert.False(row.TryGetProperty("email", out _));
            Assert.False(row.TryGetProperty("address", out _));
            Assert.Equal(JsonValueKind.Null, row.GetProperty("taxNumber").ValueKind);
            Assert.Equal(JsonValueKind.Null, row.GetProperty("phone").ValueKind);
        }

        Assert.Equal("Gizli Detay Rulman", card!.Title);
        Assert.Null(card.TaxNumber);
        Assert.Null(card.TaxOffice);
        Assert.Null(card.Phone);
        Assert.Null(card.Email);
        Assert.Null(card.Address);
    }

    [Fact]
    public async Task A_viewer_without_the_details_permission_cannot_find_a_party_by_tax_number_or_phone()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = await CreateAsync(admin, "Vergiyle Aranan");
        var (_, viewer) = await factory.SignedInWithAsync(admin, "cari.depocu2", PartiesPermissions.PartiesView);
        using var viewerClient = viewer;

        var byTaxNumber = await SearchAsync(viewer, ValidVkn);
        var byPhone = await SearchAsync(viewer, "444 12");
        var byCode = await SearchAsync(viewer, party.Code);

        Assert.DoesNotContain(byTaxNumber, p => p.Id == party.Id);
        Assert.DoesNotContain(byPhone, p => p.Id == party.Id);
        Assert.Contains(byCode, p => p.Id == party.Id);
    }

    [Theory]
    [InlineData(PartiesPermissions.PartiesDetails, "detay")]
    [InlineData(PartiesPermissions.PartiesManage, "yonet")]
    public async Task A_holder_of_the_details_or_manage_permission_sees_and_searches_everything(string permission, string suffix)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = await CreateAsync(admin, "Açık Detay " + suffix);
        var (_, holder) = await factory.SignedInWithAsync(admin, "cari.acik." + suffix, PartiesPermissions.PartiesView, permission);
        using var holderClient = holder;

        var listed = (await holder.GetFromJsonAsync<List<PartyListItem>>("/api/parties", Ct))!.Single(p => p.Id == party.Id);
        var byTaxNumber = await SearchAsync(holder, ValidVkn);
        var byPhone = await SearchAsync(holder, "444 12");
        var card = await holder.GetFromJsonAsync<PartySummary>($"/api/parties/{party.Id}", Ct);

        Assert.Equal(ValidVkn, listed.TaxNumber);
        Assert.Equal(Phone, listed.Phone);
        Assert.Contains(byTaxNumber, p => p.Id == party.Id && p.TaxNumber == ValidVkn);
        Assert.Contains(byPhone, p => p.Id == party.Id);
        Assert.Equal(ValidVkn, card!.TaxNumber);
        Assert.Equal("Kadıköy", card.TaxOffice);
        Assert.Equal(Phone, card.Phone);
        Assert.Equal("bilgi@ornek.com.tr", card.Email);
        Assert.Equal("Sanayi Cad. 1", card.Address);
    }

    private static async Task<JsonElement> RowAsync(HttpClient client, string url, Guid id)
    {
        var rows = await client.GetFromJsonAsync<List<JsonElement>>(url, Ct);
        return rows!.Single(r => r.GetProperty("id").GetGuid() == id);
    }

    private static async Task<List<PartyListItem>> SearchAsync(HttpClient client, string text) =>
        (await client.GetFromJsonAsync<List<PartyListItem>>($"/api/parties?q={Uri.EscapeDataString(text)}", Ct))!;

    private static Task<PartySummary> CreateAsync(HttpClient admin, string title) =>
        admin.PostAsync<PartySummary>("/api/parties", new SavePartyRequest(
            title, PartyKind.Company, ValidVkn, "Kadıköy", Phone, "bilgi@ornek.com.tr", "Sanayi Cad. 1", IsSupplier: true));
}
