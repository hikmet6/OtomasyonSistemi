using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Parties.Contracts;
using static Otomasyon.IntegrationTests.QuoteTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>Orders made of quotes, through the API.</summary>
internal static class QuoteOrderTestData
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static SaveQuoteLine Line(StockWorld world, ProductSummary card, decimal quantity = 10, decimal net = 5, string currency = "TRY") =>
        new(card.Id, "Rulman", quantity, world.Piece.Id, currency, 20, NetPrice: net);

    public static async Task<QuoteDetail> SentQuoteAsync(this StockWorld world, Guid party, params SaveQuoteLine[] lines) =>
        await world.Admin.SentAsync(await world.Admin.CreateQuoteAsync(Form(party, lines)));

    public static async Task<Guid> CreateCandidateAsync(this StockWorld world) => (await world.Admin.PostAsync<PartySummary>(
        "/api/parties", new SavePartyRequest(CatalogTestData.NewName("Aday"), PartyKind.Company, IsCustomer: false, IsCandidate: true))).Id;

    /// <summary>These quantities of the main lines, by their place; the whole quote when none is named.</summary>
    public static OrderQuoteRequest OrderForm(StockWorld world, QuoteDetail quote, params decimal[] quantities) => new(
        StockOperationTestData.NewKey(), quote.RowVersion, world.Branch.Id,
        [.. quote.Current.Lines.Select((l, i) => new OrderQuoteLine(l.Id, quantities.Length == 0 ? l.OpenQuantity ?? l.Quantity : quantities[i])).Where(l => l.Quantity > 0)]);

    public static Task<HttpResponseMessage> OrderAsync(this HttpClient client, QuoteDetail quote, OrderQuoteRequest form) =>
        client.PostAsJsonAsync(Address(quote, "orders"), form, Ct);

    public static async Task<QuoteDetail> OrderedAsync(this HttpClient client, QuoteDetail quote, OrderQuoteRequest form) => await ReadAsync(await client.OrderAsync(quote, form));

    public static Task<HttpResponseMessage> CompleteAsync(this HttpClient client, QuoteDetail quote, Guid quoteOrder) =>
        client.PostAsJsonAsync(Address(quote, $"orders/{quoteOrder}/complete"), new { }, Ct);

    public static Task<HttpResponseMessage> TieAsync(this HttpClient client, QuoteDetail quote, Guid line, Guid? card) =>
        client.PutAsJsonAsync(Address(quote, $"lines/{line}/card"), new TieQuoteLineRequest(card, quote.RowVersion), Ct);

    /// <summary>The orders of the customer, whoever made them.</summary>
    public static Task<List<CustomerOrder>> OrdersOfAsync(this StockWorld world, Guid party) =>
        world.InventoryAsync(db => db.CustomerOrders.AsNoTracking().Where(o => o.PartyId == party).OrderBy(o => o.CreatedAt).ToListAsync(Ct));

    public static Task<List<CustomerOrderLine>> OrderLinesAsync(this StockWorld world, Guid? order) =>
        world.InventoryAsync(db => db.OrderLines.AsNoTracking().Where(l => l.OrderId == order).OrderBy(l => l.LineNo).ToListAsync(Ct));

    public static async Task<PartySummary> PartyAsync(this HttpClient client, Guid id) => (await client.GetFromJsonAsync<PartySummary>($"/api/parties/{id}", Ct))!;
}
