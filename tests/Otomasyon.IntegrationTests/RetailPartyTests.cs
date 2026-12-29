using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Parties;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// "Perakende" (T2-08, K11): the card of a customer who gives no name is there from the first start, once, and stays whatever
/// the owner makes of it.
/// </summary>
public sealed class RetailPartyTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string Url = "/api/parties/retail";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Opened_once_and_survives_a_rename()
    {
        await using var fresh = new OtomasyonApiFactory();
        using var admin = await fresh.SignedInAsAdministratorAsync();
        var card = await RetailAsync(admin);
        Assert.Equal(("Perakende", PartyKind.Individual, true, false, true), (card.Title, card.Kind, card.IsCustomer, card.IsSupplier, card.IsActive));
        Assert.Matches(@"^C-\d{6}$", card.Code);
        Assert.Equal(card.Id, (await FindAsync(fresh))!.Id);

        await SaveAsync(admin, card.Id, new SavePartyRequest("Tezgah Müşterisi", PartyKind.Company, Phone: "0216 555 00 00", IsCustomer: true));
        await fresh.Services.InitializePartiesModuleAsync(Ct);

        var kept = await admin.GetFromJsonAsync<PartySummary>($"/api/parties/{card.Id}", Ct);
        Assert.Equal(("Tezgah Müşterisi", card.Code, "0216 555 00 00", PartyKind.Company), (kept!.Title, kept.Code, kept.Phone, kept.Kind));
        var found = await RetailAsync(admin);
        Assert.Equal((card.Id, "Tezgah Müşterisi"), (found.Id, found.Title));
        Assert.Single((await admin.GetFromJsonAsync<List<PartyListItem>>("/api/parties", Ct))!);
    }

    /// <summary>Made passive, or no customer any more: not offered, and not opened a second time.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task A_card_the_owner_put_away_is_not_offered_and_not_replaced(bool customer, bool active)
    {
        await using var fresh = new OtomasyonApiFactory();
        using var admin = await fresh.SignedInAsAdministratorAsync();
        var card = await RetailAsync(admin);

        await SaveAsync(admin, card.Id, new SavePartyRequest("Perakende", PartyKind.Individual, IsCustomer: customer, IsActive: active));
        await fresh.Services.InitializePartiesModuleAsync(Ct);

        using var response = await admin.GetAsync(Url, Ct);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var kept = (await FindAsync(fresh))!;
        Assert.Equal((active, customer), (kept.IsActive, kept.IsCustomer));
        Assert.Single((await admin.GetFromJsonAsync<List<PartyListItem>>("/api/parties", Ct))!);
    }

    /// <summary>The owner may already have a card of that name: names are not unique, so both stand and his is not touched.</summary>
    [Fact]
    public async Task A_card_of_the_same_name_keeps_its_own_life()
    {
        await using var fresh = new OtomasyonApiFactory();
        using var admin = await fresh.SignedInAsAdministratorAsync();
        await RemoveAsync(fresh, (await RetailAsync(admin)).Id);
        using var response = await admin.PostAsJsonAsync("/api/parties", new SavePartyRequest("Perakende", PartyKind.Company, IsCustomer: true), Ct);
        var own = await response.Content.ReadFromJsonAsync<PartySummary>(Ct);

        await fresh.Services.InitializePartiesModuleAsync(Ct);

        var retail = await RetailAsync(admin);
        Assert.NotEqual(own!.Id, retail.Id);
        Assert.Equal(PartyKind.Company, (await admin.GetFromJsonAsync<PartySummary>($"/api/parties/{own.Id}", Ct))!.Kind);
        Assert.Equal(2, (await admin.GetFromJsonAsync<List<PartyListItem>>("/api/parties?q=perakende&role=customer", Ct))!.Count);
    }

    [Fact]
    public async Task Servers_starting_at_once_open_one_card()
    {
        await using var fresh = new OtomasyonApiFactory();
        using var admin = await fresh.SignedInAsAdministratorAsync();
        var id = (await RetailAsync(admin)).Id;
        for (var round = 0; round < 5; round++)
        {
            await RemoveAsync(fresh, id);
            await StartLine.RunAsync(6, async _ =>
            {
                await fresh.Services.InitializePartiesModuleAsync(Ct);
                return true;
            });

            Assert.Equal(id, Assert.Single((await admin.GetFromJsonAsync<List<PartyListItem>>("/api/parties", Ct))!).Id);
        }
    }

    /// <summary>
    /// A customer file of another installation gives this card's code to a customer of its own: refused, whatever the mode, before
    /// that customer becomes the one who gives no name.
    /// </summary>
    [Theory]
    [InlineData("", false)]
    [InlineData("&mode=update", false)]
    [InlineData("", true)]
    [InlineData("&mode=update", true)]
    public async Task A_file_does_not_make_another_customer_of_it(string mode, bool renamed)
    {
        await using var fresh = new OtomasyonApiFactory();
        using var admin = await fresh.SignedInAsAdministratorAsync();
        var card = await RetailAsync(admin);
        if (renamed)
        {
            await SaveAsync(admin, card.Id, new SavePartyRequest("Tezgah Müşterisi", PartyKind.Individual, IsCustomer: true));
        }

        string[] headers = ["Kod", "Unvan", "Telefon"];
        var strange = await admin.TryAsync("cariler", ExcelTestData.Xlsx(headers, [card.Code, renamed ? "Perakende" : "Yılmaz Makine", ""], ["", "Demir Makine", ""]), mode);

        Assert.Equal((1, 1), (strange.Invalid, strange.Created));
        var issue = Assert.Single(strange.Issues);
        Assert.Equal(("Kod", $"'{card.Code}' bu kurulumda Perakende carisinin kodu. Bu satır başka bir cari ise Kod sütununu boş bırakın."), (issue.Column, issue.Message));

        // Under its own title, written as titles are compared, the row is the card's; so is one that names no title.
        foreach (var title in new[] { renamed ? "TEZGAH MÜŞTERİSİ" : "PERAKENDE", "" })
        {
            var own = await admin.TryAsync("cariler", ExcelTestData.Xlsx(headers, [card.Code, title, "0216 555 00 00"]), mode);
            Assert.Equal((0, mode.Length > 0 ? 1 : 0, mode.Length > 0 ? 0 : 1), (own.Invalid, own.Updated, own.Unchanged));
        }
    }

    [Fact]
    public async Task Seeing_it_needs_the_right_to_see_parties()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, viewer) = await factory.SignedInWithAsync(admin, "perakende.gorur", PartiesPermissions.PartiesView);
        var (_, nobody) = await factory.SignedInWithAsync(admin, "perakende.hicbir");
        using (viewer)
        using (nobody)
        {
            Assert.Equal("Perakende", (await RetailAsync(viewer)).Title);
            using var refused = await nobody.GetAsync(Url, Ct);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }
    }

    private static async Task<PartyListItem> RetailAsync(HttpClient client) => (await client.GetFromJsonAsync<PartyListItem>(Url, Ct))!;

    private static async Task SaveAsync(HttpClient admin, Guid id, SavePartyRequest request)
    {
        using var response = await admin.PutAsJsonAsync($"/api/parties/{id}", request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<PartyReference?> FindAsync(OtomasyonApiFactory of)
    {
        await using var scope = of.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IPartyDirectory>().FindRetailAsync(Ct);
    }

    private static async Task RemoveAsync(OtomasyonApiFactory of, Guid id)
    {
        await using var connection = new SqlConnection(of.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon"));
        await connection.OpenAsync(Ct);
        await using var command = new SqlCommand("DELETE parties.Parties WHERE Id = @id", connection);
        command.Parameters.AddWithValue("@id", id);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }
}
