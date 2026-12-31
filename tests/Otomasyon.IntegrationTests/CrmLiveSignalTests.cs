using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.SharedKernel.Live;
using static Otomasyon.IntegrationTests.CrmTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>Every write on a company card sends PartyCrm with the company, and nothing of what was written.</summary>
public sealed class CrmLiveSignalTests(LiveHubApiFactory factory) : IClassFixture<LiveHubApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_write_sends_the_company_and_a_refused_one_nothing()
    {
        var admin = await factory.AdministratorAsync();
        var http = admin.Http;
        var party = (await http.CreatePartyAsync(isSupplier: false)).Id;
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        Func<LiveSignal, bool> ours = s => s.Topic == LiveTopic.PartyCrm && s.DocumentId == party && s.ProductIds.Count == 0 && s.BranchIds.Count == 0;

        using var refused = await http.PostAsJsonAsync(Contacts(party), Person(" "), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        await listener.AssertNoneAsync(s => s.Topic == LiveTopic.PartyCrm);

        ContactInfo person = null!;
        ActivityInfo made = null!;
        await listener.WaitForNewAsync(ours, async () => person = await http.CreateContactAsync(party));
        await listener.WaitForNewAsync(ours, async () => (await http.PutAsJsonAsync($"{Contacts(party)}/{person.Id}", Person("Yeni"), Ct)).EnsureSuccessStatusCode());
        await listener.WaitForNewAsync(ours, async () => made = await http.CreateActivityAsync(party));
        await listener.WaitForNewAsync(ours, async () => (await http.PutAsJsonAsync($"{Activities(party)}/{made.Id}", Call("Yeni"), Ct)).EnsureSuccessStatusCode());
        await listener.WaitForNewAsync(ours, async () => (await http.DeleteAsync($"{Activities(party)}/{made.Id}", Ct)).EnsureSuccessStatusCode());
    }
}
