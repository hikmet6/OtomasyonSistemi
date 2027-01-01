using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.IntegrationTests;

/// <summary>Quotes through the API.</summary>
internal static class QuoteTestData
{
    public const string Quotes = "/api/quotes";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static DateOnly Today => IstanbulTime.DayOf(DateTimeOffset.UtcNow);

    public static string Draft(Guid quote) => $"{Quotes}/{quote}/draft";

    /// <summary>A free-text line at a net price.</summary>
    public static SaveQuoteLine Text(Guid unit, string text = "Özel imalat burç", decimal quantity = 2, decimal? net = 90, string currency = "TRY") =>
        new(null, text, quantity, unit, currency, 20, NetPrice: net);

    public static SaveQuoteRequest Form(Guid party, params SaveQuoteLine[] lines) =>
        new(party, Today, Today.AddDays(15), lines, IdempotencyKey: StockOperationTestData.NewKey());

    public static Task<QuoteDetail> CreateQuoteAsync(this HttpClient client, SaveQuoteRequest form) => client.PostAsync<QuoteDetail>(Quotes, form);

    public static async Task<QuoteDetail> QuoteAsync(this HttpClient client, Guid id) => (await client.GetFromJsonAsync<QuoteDetail>($"{Quotes}/{id}", Ct))!;

    public static Task<HttpResponseMessage> SaveDraftAsync(this HttpClient client, QuoteDetail quote, SaveQuoteRequest form) =>
        client.PutAsJsonAsync(Draft(quote.Id), form with { RowVersion = quote.Current.RowVersion }, Ct);

    public static async Task<QuoteDetail> SavedDraftAsync(this HttpClient client, QuoteDetail quote, SaveQuoteRequest form)
    {
        using var response = await client.SaveDraftAsync(quote, form);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<QuoteDetail>(Ct))!;
    }

    public static async Task<Guid> CreateCustomerAsync(this HttpClient client) => (await client.CreatePartyAsync(isSupplier: false)).Id;

    /// <summary>A unit that takes fractions.</summary>
    public static Task<UnitSummary> CreateMetreAsync(this HttpClient client) =>
        client.PostAsync<UnitSummary>("/api/units", new SaveUnitRequest(CatalogTestData.NewName("Metre"), "m", AllowsFraction: true));

    /// <summary>A card with a second unit of ten.</summary>
    public static Task<ProductSummary> CreateBoxedProductAsync(this HttpClient client, CatalogTestData.Setup setup, Guid box, string designation) =>
        client.CreateProductAsync(setup.ProductRequest(designation) with { Units = [new ProductUnit(box, 10)] });

    public static string Address(QuoteDetail quote, string action) => $"{Quotes}/{quote.Id}/{action}";

    /// <summary>send, revisions or reopen.</summary>
    public static Task<HttpResponseMessage> ActAsync(this HttpClient client, QuoteDetail quote, string action, byte[]? version) =>
        client.PostAsJsonAsync(Address(quote, action), new QuoteActionRequest(version), Ct);

    public static async Task<QuoteDetail> DoneAsync(this HttpClient client, QuoteDetail quote, string action, byte[]? version) =>
        await ReadAsync(await client.ActAsync(quote, action, version));

    public static Task<QuoteDetail> SentAsync(this HttpClient client, QuoteDetail quote) => client.DoneAsync(quote, "send", quote.Current.RowVersion);

    public static Task<HttpResponseMessage> CloseAsync(this HttpClient client, QuoteDetail quote, CloseQuoteRequest request) =>
        client.PostAsJsonAsync(Address(quote, "close"), request with { RowVersion = quote.RowVersion }, Ct);

    /// <summary>Deletes the open draft.</summary>
    public static async Task<HttpResponseMessage> DiscardAsync(this HttpClient client, QuoteDetail quote)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, Draft(quote.Id)) { Content = JsonContent.Create(new QuoteActionRequest(quote.Current.RowVersion)) };
        return await client.SendAsync(request, Ct);
    }

    public static async Task<QuoteDetail> ReadAsync(HttpResponseMessage response)
    {
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<QuoteDetail>(Ct))!;
    }

    /// <summary>Marks the quote's last revision as sent without the rules of sending, so on a day of the past too.</summary>
    public static Task MarkSentAsync(OtomasyonApiFactory factory, Guid quote, int validDays = 15) => ReportingModuleTests.ScalarAsync(
        factory,
        $"UPDATE crm.QuoteRevisions SET SentAt = SYSUTCDATETIME(), ValidUntil = '{Today.AddDays(validDays):yyyy-MM-dd}' WHERE QuoteId = '{quote}' AND SentAt IS NULL; SELECT @@ROWCOUNT");
}
