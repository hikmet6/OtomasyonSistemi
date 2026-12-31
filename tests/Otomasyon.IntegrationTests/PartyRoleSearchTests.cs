using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The party search filtered by role (issue 11): a customer picker lists customers only, a supplier picker suppliers only,
/// and the filter runs before the suggestion cap, so suppliers never crowd customers out.
/// </summary>
public sealed class PartyRoleSearchTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_role_filter_keeps_customers_or_suppliers_and_a_party_of_both_roles_is_in_both()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var word = "Rolcari" + Guid.NewGuid().ToString("N")[..6];
        var customer = await CreateAsync(admin, $"{word} B Müşteri", customer: true, supplier: false);
        var supplier = await CreateAsync(admin, $"{word} C Tedarikçi", customer: false, supplier: true);
        var both = await CreateAsync(admin, $"{word} A Her İkisi", customer: true, supplier: true);

        var customers = await SearchAsync(admin, word, "customer");
        var suppliers = await SearchAsync(admin, word, "supplier");
        var all = await SearchAsync(admin, word, null);

        Assert.Equal([both.Id, customer.Id], customers.Select(p => p.Id));
        Assert.Equal([both.Id, supplier.Id], suppliers.Select(p => p.Id));
        Assert.Equal(3, all.Count);
    }

    /// <summary>A candidate is found as one and as somebody to quote; not as a customer, nor by a report unless it is or was a supplier.</summary>
    [Fact]
    public async Task Each_role_keeps_its_candidates()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var word = "Adaycari" + Guid.NewGuid().ToString("N")[..6];
        var customer = await CreateAsync(admin, $"{word} A Müşteri", customer: true, supplier: false);
        var candidate = await CreateAsync(admin, $"{word} B Aday", customer: false, supplier: false, candidate: true);
        var both = await CreateAsync(admin, $"{word} C Aday Tedarikçi", customer: false, supplier: true, candidate: true);
        var supplier = await CreateAsync(admin, $"{word} D Tedarikçi", customer: false, supplier: true);
        var neither = await CreateAsync(admin, $"{word} E Hiçbiri", customer: false, supplier: false);
        var former = await CreateAsync(admin, $"{word} F Eski Tedarikçi", customer: false, supplier: true);
        using var saved = await admin.PutAsJsonAsync($"/api/parties/{former.Id}", new SavePartyRequest(former.Title, former.Kind, IsCandidate: true), Ct);
        Assert.Equal(System.Net.HttpStatusCode.OK, saved.StatusCode);

        Task<IEnumerable<Guid>> FoundAsync(string? role) => SearchAsync(admin, word, role).ContinueWith(t => t.Result.Select(p => p.Id), Ct, default, TaskScheduler.Default);
        Assert.Equal([customer.Id], await FoundAsync("customer"));
        Assert.Equal([candidate.Id, both.Id, former.Id], await FoundAsync("candidate"));
        Assert.Equal([customer.Id, candidate.Id, both.Id, former.Id], await FoundAsync("quotable"));
        Assert.Equal([both.Id, supplier.Id], await FoundAsync("supplier"));
        Assert.Equal([customer.Id, both.Id, supplier.Id, neither.Id, former.Id], await FoundAsync("recorded"));
        Assert.Equal([customer.Id, candidate.Id, both.Id, supplier.Id, neither.Id, former.Id], await FoundAsync(null));
    }

    [Fact]
    public async Task Suppliers_never_fill_the_customer_suggestions()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var word = "Kalabalik" + Guid.NewGuid().ToString("N")[..6];
        for (var i = 0; i < 25; i++)
        {
            await CreateAsync(admin, $"{word} A Tedarikçi {i:D2}", customer: false, supplier: true);
        }

        var customer = await CreateAsync(admin, $"{word} Z Müşteri", customer: true, supplier: false);

        var customers = await SearchAsync(admin, word, "customer");

        Assert.Equal([customer.Id], customers.Select(p => p.Id));
    }

    [Fact]
    public async Task An_unknown_role_is_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var response = await admin.GetAsync("/api/parties?q=abcd&role=banka", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Without_a_search_text_the_role_filters_the_list_too()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var supplier = await CreateAsync(admin, "Liste Tedarikçi " + Guid.NewGuid().ToString("N")[..6], customer: false, supplier: true);

        var customers = (await admin.GetFromJsonAsync<List<PartyListItem>>("/api/parties?role=customer", Ct))!;

        Assert.DoesNotContain(customers, p => p.Id == supplier.Id);
        Assert.All(customers, p => Assert.True(p.IsCustomer));
    }

    private static async Task<List<PartyListItem>> SearchAsync(HttpClient client, string text, string? role) =>
        (await client.GetFromJsonAsync<List<PartyListItem>>(
            $"/api/parties?q={Uri.EscapeDataString(text)}{(role is null ? string.Empty : "&role=" + role)}", Ct))!;

    private static Task<PartySummary> CreateAsync(HttpClient admin, string title, bool customer, bool supplier, bool candidate = false) =>
        admin.PostAsync<PartySummary>("/api/parties", new SavePartyRequest(title, PartyKind.Company, IsCustomer: customer, IsSupplier: supplier, IsCandidate: candidate));
}

/// <summary><see cref="IPartyDirectory.FindManyAsync"/> (issue 11): the parties of a list in one query, with the customer flag.</summary>
public sealed class PartyDirectoryManyTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Many_parties_are_read_in_one_query_with_their_roles_and_an_unknown_id_is_left_out()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var parties = new List<PartySummary>();
        for (var i = 0; i < 12; i++)
        {
            parties.Add(await admin.PostAsync<PartySummary>(
                "/api/parties", new SavePartyRequest($"Çoklu Cari {i:D2}", PartyKind.Company, IsCustomer: i % 2 == 0, IsSupplier: i % 3 == 0, IsActive: i != 5)));
        }

        var unknown = Guid.NewGuid();
        IReadOnlyDictionary<Guid, PartyReference> found;
        int commands;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var directory = scope.ServiceProvider.GetRequiredService<IPartyDirectory>();
            using var counter = new CommandCounter(factory, "PartiesDbContext");
            found = await directory.FindManyAsync([.. parties.Select(p => p.Id), unknown], Ct);
            commands = counter.Count;
        }

        Assert.Equal(1, commands);
        Assert.Equal(12, found.Count);
        Assert.False(found.ContainsKey(unknown));
        foreach (var party in parties)
        {
            var reference = found[party.Id];
            Assert.Equal((party.Code, party.Title, party.IsCustomer, party.IsSupplier, party.IsActive),
                (reference.Code, reference.Name, reference.IsCustomer, reference.IsSupplier, reference.IsActive));
        }

        Assert.Empty(await RunAsync(directory => directory.FindManyAsync([], Ct)));
        Assert.True((await RunAsync(directory => directory.FindAsync(parties[0].Id, Ct)))!.IsCustomer);
    }

    private async Task<T> RunAsync<T>(Func<IPartyDirectory, Task<T>> work)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<IPartyDirectory>());
    }
}
