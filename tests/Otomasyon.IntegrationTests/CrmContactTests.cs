using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using static Otomasyon.IntegrationTests.CrmTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>The contact persons of a company card: who sees what of them (KVKK), and what a save may do.</summary>
public sealed class CrmContactTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_personal_fields_are_null_without_the_details_or_the_manage_permission()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = (await admin.CreatePartyAsync(isSupplier: false)).Id;
        var person = await admin.CreateContactAsync(party);
        using var viewer = await SignedInAsync(admin, CrmPermissions.ContactsView);
        using var details = await SignedInAsync(admin, CrmPermissions.ContactsView, CrmPermissions.ContactsDetails);
        using var manager = await SignedInAsync(admin, CrmPermissions.ContactsView, CrmPermissions.ContactsManage);

        var seen = Assert.Single(await viewer.ContactsAsync(party));
        Assert.Equal(("Ali Veli", "Satın alma"), (seen.FullName, seen.Role));
        Assert.Equal((null, null, null, null), (seen.Mobile, seen.Phone, seen.Email, seen.Note));
        Assert.Equal(person, Assert.Single(await details.ContactsAsync(party)));
        Assert.Equal(person, Assert.Single(await manager.ContactsAsync(party)));
    }

    [Fact]
    public async Task Each_call_needs_its_own_permission()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = (await admin.CreatePartyAsync(isSupplier: false)).Id;
        var person = await admin.CreateContactAsync(party);
        using var viewer = await SignedInAsync(admin, CrmPermissions.ContactsView, CrmPermissions.ContactsDetails);
        using var other = await SignedInAsync(admin, CrmPermissions.ActivitiesView, CrmPermissions.ActivitiesManage);

        using var read = await other.GetAsync(Contacts(party), Ct);
        using var create = await viewer.PostAsJsonAsync(Contacts(party), Person(), Ct);
        using var update = await viewer.PutAsJsonAsync($"{Contacts(party)}/{person.Id}", Person(), Ct);

        Assert.All([read, create, update], r => Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode));
    }

    [Fact]
    public async Task The_same_key_answers_the_person_it_made_and_another_company_has_its_own()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = (await admin.CreatePartyAsync(isSupplier: false)).Id;
        var second = (await admin.CreatePartyAsync(isSupplier: false)).Id;
        var request = Person();

        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => admin.PostAsJsonAsync(Contacts(party), request, Ct)));
        var bodies = await Task.WhenAll(answers.Select(a => a.Content.ReadFromJsonAsync<ContactInfo>(Ct)));

        Assert.Equal(1, answers.Count(a => a.StatusCode == HttpStatusCode.Created));
        Assert.Equal(5, answers.Count(a => a.StatusCode == HttpStatusCode.OK));
        Assert.Single(bodies.Distinct());
        Assert.Single(await admin.ContactsAsync(party));
        Assert.NotEqual(bodies[0]!.Id, (await admin.CreateContactAsync(second, request)).Id);
    }

    [Fact]
    public async Task A_form_without_a_key_or_a_name_and_an_unknown_company_are_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = (await admin.CreatePartyAsync(isSupplier: false)).Id;

        using var keyless = await admin.PostAsJsonAsync(Contacts(party), Person() with { IdempotencyKey = null }, Ct);
        using var nameless = await admin.PostAsJsonAsync(Contacts(party), Person(" "), Ct);
        using var unknown = await admin.PostAsJsonAsync(Contacts(Guid.NewGuid()), Person(), Ct);
        using var unread = await admin.GetAsync(Contacts(Guid.NewGuid()), Ct);

        Assert.Equal("idempotencyKey", (await StockOperationTestData.FieldErrorAsync(keyless)).Field);
        Assert.Equal("fullName", (await StockOperationTestData.FieldErrorAsync(nameless)).Field);
        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (unknown.StatusCode, unread.StatusCode));
        Assert.Empty(await admin.ContactsAsync(party));
    }

    /// <summary>KVKK erasure: the fields are emptied and the person is made passive; passive ones come last.</summary>
    [Fact]
    public async Task The_fields_can_be_emptied_and_the_person_made_passive()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = (await admin.CreatePartyAsync(isSupplier: false)).Id;
        var person = await admin.CreateContactAsync(party, Person("Ali"));
        await admin.CreateContactAsync(party, Person("Zeynep"));

        using var saved = await admin.PutAsJsonAsync($"{Contacts(party)}/{person.Id}", new SaveContactRequest("Silindi", IsActive: false, RowVersion: person.RowVersion), Ct);

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var listed = await admin.ContactsAsync(party);
        Assert.Equal(["Zeynep", "Silindi"], listed.Select(c => c.FullName));
        Assert.Equal(new ContactInfo(person.Id, party, "Silindi", null, null, null, null, null, false, listed[1].RowVersion), listed[1]);
    }

    [Fact]
    public async Task A_person_is_not_found_under_another_company()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = (await admin.CreatePartyAsync(isSupplier: false)).Id;
        var other = (await admin.CreatePartyAsync(isSupplier: false)).Id;
        var person = await admin.CreateContactAsync(party);

        using var saved = await admin.PutAsJsonAsync($"{Contacts(other)}/{person.Id}", Person("Başka"), Ct);

        Assert.Equal(HttpStatusCode.NotFound, saved.StatusCode);
        Assert.Equal(person, Assert.Single(await admin.ContactsAsync(party)));
    }

    [Theory]
    [InlineData(CrmPermissions.ContactsView, "İlgili Kişiler", "Görüntüle")]
    [InlineData(CrmPermissions.ContactsDetails, "İlgili Kişiler", "Kişi detaylarını görme")]
    [InlineData(CrmPermissions.ContactsManage, "İlgili Kişiler", "Yönet")]
    [InlineData(CrmPermissions.ActivitiesView, "Aktiviteler", "Görüntüle")]
    [InlineData(CrmPermissions.ActivitiesManage, "Aktiviteler", "Yönet")]
    public async Task Each_permission_reaches_the_branch_manager_sales_and_the_administrator(string key, string feature, string action)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var definition = Assert.Single(factory.Services.GetServices<PermissionDefinition>(), d => d.Key == key);
        var roles = (await admin.GetFromJsonAsync<List<RoleSummary>>("/api/roles", Ct))!;

        Assert.Equal(("CRM", feature, action), (definition.Module, definition.Feature, definition.Action));
        string[] expected = [StartingRoles.Administrator, StartingRoles.BranchManager, StartingRoles.Sales];
        Assert.Equal(
            expected.Order(StringComparer.Ordinal),
            roles.Where(r => r.Permissions.Any(g => g.Key == key && g.Channels == Channels.All)).Select(r => r.Name).Order(StringComparer.Ordinal));
    }

    private async Task<HttpClient> SignedInAsync(HttpClient admin, params string[] permissions) =>
        (await factory.SignedInWithAsync(admin, "kisi." + Guid.NewGuid().ToString("N")[..8], permissions)).Client;
}
