using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Crm.Contracts;
using static Otomasyon.IntegrationTests.CrmTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>The activities of a company card: what is written, by whom, for whom, and what is left of a deleted one.</summary>
public sealed class CrmActivityTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_newest_comes_first_page_by_page()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = (await admin.CreatePartyAsync(isSupplier: false)).Id;
        foreach (var minutes in new[] { 30, 10, 20 })
        {
            await admin.CreateActivityAsync(party, Call($"{minutes} dakika önce", minutesAgo: minutes));
        }

        var first = await admin.ActivitiesAsync(party, "?take=2");
        var rest = await admin.ActivitiesAsync(party, "?skip=2&take=2");
        using var wrong = await admin.GetAsync(Activities(party) + "?take=101", Ct);

        Assert.Equal(["10 dakika önce", "20 dakika önce"], first.Items.Select(a => a.Text));
        Assert.Equal(["30 dakika önce"], rest.Items.Select(a => a.Text));
        Assert.Equal((3, 3), (first.Total, rest.Total));
        Assert.Equal("take", (await StockOperationTestData.FieldErrorAsync(wrong)).Field);
    }

    /// <summary>The window writes whole minutes, so equal times are common: the pages still hold every record once, in one order.</summary>
    [Fact]
    public async Task Records_of_the_same_minute_keep_their_order_over_the_pages()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = (await admin.CreatePartyAsync(isSupplier: false)).Id;
        var at = DateTimeOffset.UtcNow.AddHours(-1);
        List<Guid> made = [];
        for (var i = 0; i < 5; i++)
        {
            made.Add((await admin.CreateActivityAsync(party, Call() with { OccurredAt = at })).Id);
        }

        List<Guid> read = [];
        for (var skip = 0; skip < 5; skip += 2)
        {
            read.AddRange((await admin.ActivitiesAsync(party, $"?skip={skip}&take=2")).Items.Select(a => a.Id));
        }

        Assert.Equal(Enumerable.Reverse(made), read);
    }

    [Fact]
    public async Task An_edit_says_who_and_when_and_keeps_the_name_written_then()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = (await admin.CreatePartyAsync(isSupplier: false)).Id;
        var person = await admin.CreateContactAsync(party);
        var made = await admin.CreateActivityAsync(party, Call(contact: person.Id));
        Assert.Equal((person.Id, "Ali Veli", null), (made.ContactId, made.ContactName, made.UpdatedAt));
        Assert.NotNull(made.CreatedByName);
        using var renamed = await admin.PutAsJsonAsync($"{Contacts(party)}/{person.Id}", new SaveContactRequest("Ali Yeni"), Ct);
        var (user, colleague) = await factory.SignedInWithAsync(
            admin, "aktivite." + Guid.NewGuid().ToString("N")[..8], CrmPermissions.ActivitiesView, CrmPermissions.ActivitiesManage, CrmPermissions.ContactsView);
        using var client = colleague;

        using var saved = await colleague.PutAsJsonAsync(
            $"{Activities(party)}/{made.Id}", new SaveActivityRequest(ActivityKind.Visit, made.OccurredAt, "Düzeltildi", person.Id, made.RowVersion), Ct);

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var stored = Assert.Single((await admin.ActivitiesAsync(party)).Items);
        Assert.Equal((ActivityKind.Visit, "Düzeltildi", "Ali Veli"), (stored.Kind, stored.Text, stored.ContactName));
        Assert.Equal((made.CreatedByName, user.FullName), (stored.CreatedByName, stored.UpdatedByName));
        Assert.NotNull(stored.UpdatedAt);
    }

    [Fact]
    public async Task What_is_still_to_come_and_the_person_of_another_company_are_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = (await admin.CreatePartyAsync(isSupplier: false)).Id;
        var stranger = await admin.CreateContactAsync((await admin.CreatePartyAsync(isSupplier: false)).Id);
        var made = await admin.CreateActivityAsync(party);

        using var tomorrow = await admin.PostAsJsonAsync(Activities(party), Call(minutesAgo: -24 * 60), Ct);
        using var foreign = await admin.PostAsJsonAsync(Activities(party), Call(contact: stranger.Id), Ct);
        using var moved = await admin.PutAsJsonAsync($"{Activities(party)}/{made.Id}", Call(contact: stranger.Id), Ct);

        Assert.Equal("occurredAt", (await StockOperationTestData.FieldErrorAsync(tomorrow)).Field);
        Assert.Equal("contactId", (await StockOperationTestData.FieldErrorAsync(foreign)).Field);
        Assert.Equal("contactId", (await StockOperationTestData.FieldErrorAsync(moved)).Field);
        Assert.Equal(made, Assert.Single((await admin.ActivitiesAsync(party)).Items));
    }

    /// <summary>The text and the name are personal data and go with the deletion; the kind, the time and who deleted it stay (KVKK).</summary>
    [Fact]
    public async Task A_deleted_activity_is_shown_nowhere_and_loses_its_text_and_name()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = (await admin.CreatePartyAsync(isSupplier: false)).Id;
        var person = await admin.CreateContactAsync(party);
        var request = Call("Gizli görüşme", person.Id, minutesAgo: 90);
        var made = await admin.CreateActivityAsync(party, request);
        var (user, colleague) = await factory.SignedInWithAsync(admin, "silen." + Guid.NewGuid().ToString("N")[..8], CrmPermissions.ActivitiesManage);
        using var client = colleague;

        using var deleted = await colleague.DeleteActivityAsync(party, made.Id, made.RowVersion);
        using var again = await colleague.DeleteActivityAsync(party, made.Id, made.RowVersion);
        using var edited = await admin.PutAsJsonAsync($"{Activities(party)}/{made.Id}", Call(), Ct);
        using var resent = await admin.PostAsJsonAsync(Activities(party), request, Ct);

        Assert.Equal(
            (HttpStatusCode.NoContent, HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.Conflict),
            (deleted.StatusCode, again.StatusCode, edited.StatusCode, resent.StatusCode));
        var page = await admin.ActivitiesAsync(party);
        Assert.Equal((0, 0), (page.Items.Count, page.Total));
        Assert.Equal(1, await ReportingModuleTests.ScalarAsync(factory,
            $"SELECT COUNT(*) FROM crm.Activities WHERE Id = '{made.Id}' AND Text = N'' AND ContactName IS NULL AND ContactId IS NULL AND Kind = {(int)ActivityKind.Phone} "
            + $"AND DATEDIFF(second, OccurredAt, '{request.OccurredAt:O}') = 0 AND DeletedBy = '{user.Id}' AND DeletedAt IS NOT NULL"));
    }

    /// <summary>A text corrected since the caller read the record is not lost to a deletion agreed to before.</summary>
    [Fact]
    public async Task A_record_changed_since_it_was_read_is_not_deleted()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = (await admin.CreatePartyAsync(isSupplier: false)).Id;
        var made = await admin.CreateActivityAsync(party, Call("yanlış giriş"));
        using var corrected = await admin.PutAsJsonAsync($"{Activities(party)}/{made.Id}", Call("Depo gezildi"), Ct);

        using var refused = await admin.DeleteActivityAsync(party, made.Id, made.RowVersion);
        var stored = Assert.Single((await admin.ActivitiesAsync(party)).Items);
        using var deleted = await admin.DeleteActivityAsync(party, made.Id, stored.RowVersion);

        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.NoContent), (refused.StatusCode, deleted.StatusCode));
        Assert.Contains("silinmedi", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal("Depo gezildi", stored.Text);
        Assert.Empty((await admin.ActivitiesAsync(party)).Items);
    }

    [Fact]
    public async Task An_activity_is_not_found_under_another_company()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = (await admin.CreatePartyAsync(isSupplier: false)).Id;
        var other = (await admin.CreatePartyAsync(isSupplier: false)).Id;
        var made = await admin.CreateActivityAsync(party);

        using var saved = await admin.PutAsJsonAsync($"{Activities(other)}/{made.Id}", Call("Başka"), Ct);
        using var deleted = await admin.DeleteActivityAsync(other, made.Id, made.RowVersion);

        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (saved.StatusCode, deleted.StatusCode));
        Assert.Equal(made, Assert.Single((await admin.ActivitiesAsync(party)).Items));
    }

    [Fact]
    public async Task The_same_key_answers_the_activity_it_made()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = (await admin.CreatePartyAsync(isSupplier: false)).Id;
        var request = Call();

        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => admin.PostAsJsonAsync(Activities(party), request, Ct)));
        var bodies = await Task.WhenAll(answers.Select(a => a.Content.ReadFromJsonAsync<ActivityInfo>(Ct)));

        Assert.Equal(1, answers.Count(a => a.StatusCode == HttpStatusCode.Created));
        Assert.Single(bodies.Select(b => b!.Id).Distinct());
        Assert.Equal(1, (await admin.ActivitiesAsync(party)).Total);
    }

    /// <summary>The name of a contact person needs its own permission here too; an edit by who does not see it leaves it.</summary>
    [Fact]
    public async Task Without_the_contacts_permission_the_name_is_null_and_stays_as_it_is()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = (await admin.CreatePartyAsync(isSupplier: false)).Id;
        var person = await admin.CreateContactAsync(party);
        var made = await admin.CreateActivityAsync(party, Call(contact: person.Id));
        using var client = await SignedInAsync(admin, CrmPermissions.ActivitiesView, CrmPermissions.ActivitiesManage);

        var seen = Assert.Single((await client.ActivitiesAsync(party)).Items);
        using var saved = await client.PutAsJsonAsync($"{Activities(party)}/{made.Id}", new SaveActivityRequest(seen.Kind, seen.OccurredAt, "Düzeltildi", seen.ContactId, seen.RowVersion), Ct);
        using var chosen = await client.PostAsJsonAsync(Activities(party), Call(contact: person.Id), Ct);

        Assert.Equal((null, null, false), (seen.ContactId, seen.ContactName, seen.ContactShown));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal("contactId", (await StockOperationTestData.FieldErrorAsync(chosen)).Field);
        var stored = Assert.Single((await admin.ActivitiesAsync(party)).Items);
        Assert.Equal(("Düzeltildi", person.Id, "Ali Veli"), (stored.Text, stored.ContactId, stored.ContactName));
    }

    /// <summary>The right to see the persons came after the form was opened: the person it never showed stays, unless another is chosen.</summary>
    [Fact]
    public async Task A_form_that_did_not_show_the_person_does_not_take_it_away()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = (await admin.CreatePartyAsync(isSupplier: false)).Id;
        var (ali, zeynep) = (await admin.CreateContactAsync(party), await admin.CreateContactAsync(party, Person("Zeynep Ak")));
        var made = await admin.CreateActivityAsync(party, Call(contact: ali.Id));
        async Task<(Guid?, string?)> SavedAsync(SaveActivityRequest request)
        {
            using var saved = await admin.PutAsJsonAsync($"{Activities(party)}/{made.Id}", request, Ct);
            var info = (await saved.Content.ReadFromJsonAsync<ActivityInfo>(Ct))!;
            return (info.ContactId, info.ContactName);
        }

        Assert.Equal((ali.Id, "Ali Veli"), await SavedAsync(Call("Düzeltildi") with { ContactShown = false }));
        Assert.Equal((zeynep.Id, "Zeynep Ak"), await SavedAsync(Call(contact: zeynep.Id) with { ContactShown = false }));
        Assert.Equal((null, null), await SavedAsync(Call()));
    }

    [Fact]
    public async Task Each_call_needs_its_own_permission()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var party = (await admin.CreatePartyAsync(isSupplier: false)).Id;
        var made = await admin.CreateActivityAsync(party);
        using var viewer = await SignedInAsync(admin, CrmPermissions.ActivitiesView);
        using var other = await SignedInAsync(admin, CrmPermissions.ContactsView, CrmPermissions.ContactsManage);

        using var read = await other.GetAsync(Activities(party), Ct);
        using var create = await viewer.PostAsJsonAsync(Activities(party), Call(), Ct);
        using var update = await viewer.PutAsJsonAsync($"{Activities(party)}/{made.Id}", Call(), Ct);
        using var delete = await viewer.DeleteActivityAsync(party, made.Id, made.RowVersion);

        Assert.All([read, create, update, delete], r => Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode));
        Assert.Equal(made with { ContactShown = false }, Assert.Single((await viewer.ActivitiesAsync(party)).Items));
    }

    private async Task<HttpClient> SignedInAsync(HttpClient admin, params string[] permissions) =>
        (await factory.SignedInWithAsync(admin, "aktivite." + Guid.NewGuid().ToString("N")[..8], permissions)).Client;
}
