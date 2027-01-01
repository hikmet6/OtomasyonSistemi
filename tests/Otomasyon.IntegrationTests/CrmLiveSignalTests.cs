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
        await listener.WaitForNewAsync(ours, async () => (await http.DeleteActivityAsync(party, made.Id, version: null)).EnsureSuccessStatusCode());
    }

    /// <summary>A quote names itself; a new one nothing, since its id is not asked for in the address.</summary>
    [Fact]
    public async Task Every_write_of_a_quote_sends_it_and_a_refused_one_nothing()
    {
        var admin = await factory.AdministratorAsync();
        var http = admin.Http;
        var form = QuoteTestData.Form(await http.CreateCustomerAsync(), QuoteTestData.Text((await http.CreateUnitAsync()).Id));
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        using var refused = await http.PostAsJsonAsync(QuoteTestData.Quotes, form with { PartyId = Guid.NewGuid() }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        await listener.AssertNoneAsync(s => s.Topic == LiveTopic.Quotes);

        QuoteDetail made = null!;
        await listener.WaitForNewAsync(s => s.Topic == LiveTopic.Quotes && s.DocumentId is null, async () => made = await http.CreateQuoteAsync(form));
        await listener.WaitForNewAsync(s => s.Topic == LiveTopic.Quotes && s.DocumentId == made.Id, async () => made = await http.SavedDraftAsync(made, form));

        Func<LiveSignal, bool> ours = s => s.Topic == LiveTopic.Quotes && s.DocumentId == made.Id;
        await listener.WaitForNewAsync(ours, async () => made = await http.SentAsync(made));
        await listener.WaitForNewAsync(ours, async () => made = await http.DoneAsync(made, "revisions", made.RowVersion));
        await listener.WaitForNewAsync(ours, async () => made = await QuoteTestData.ReadAsync(await http.DiscardAsync(made)));
        await listener.WaitForNewAsync(ours, async () => made = await QuoteTestData.ReadAsync(await http.CloseAsync(made, new(QuoteCloseKind.Lost))));
        await listener.WaitForNewAsync(ours, async () => made = await http.DoneAsync(made, "reopen", made.RowVersion));
    }

    /// <summary>An order made of a quote is news of both modules: the quote, the order and what is left to sell.</summary>
    [Fact]
    public async Task An_order_made_of_a_quote_sends_the_quote_the_order_and_the_stock()
    {
        var admin = await factory.AdministratorAsync();
        var world = await StockWorld.CreateAsync(factory, admin.Http);
        var card = await world.BearingAsync();
        var quote = await world.SentQuoteAsync(await world.Admin.CreateCustomerAsync(), QuoteOrderTestData.Line(world, card));
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        QuoteDetail ordered = null!;
        await listener.WaitForNewAsync(
            s => s.Topic == LiveTopic.Quotes && s.DocumentId == quote.Id,
            async () => ordered = await world.Admin.OrderedAsync(quote, QuoteOrderTestData.OrderForm(world, quote)));
        await listener.WaitForAsync(s => s.Topic == LiveTopic.Reservations && s.DocumentId == ordered.Orders[0].OrderId && s.TouchesProduct(card.Id) && s.TouchesBranch(world.Branch.Id));
        await listener.WaitForAsync(s => s.Topic == LiveTopic.Stock && s.TouchesProduct(card.Id) && s.TouchesBranch(world.Branch.Id));
    }
}
