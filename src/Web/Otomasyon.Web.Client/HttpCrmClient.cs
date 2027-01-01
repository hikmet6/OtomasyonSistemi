using System.Net.Http.Json;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Web.Ui.Crm;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Client;

/// <summary>The Crm API over the browser's HTTP stack.</summary>
internal sealed class HttpCrmClient(HttpClient http) : ICrmClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<IReadOnlyList<ContactInfo>>> GetContactsAsync(Guid partyId) => api.GetListAsync<ContactInfo>(Contacts(partyId));

    public Task<ApiResult<ContactInfo>> CreateContactAsync(Guid partyId, SaveContactRequest request) =>
        api.SendAsync<ContactInfo>(HttpMethod.Post, Contacts(partyId), request);

    public Task<ApiResult<ContactInfo>> UpdateContactAsync(Guid partyId, Guid contactId, SaveContactRequest request) =>
        api.SendAsync<ContactInfo>(HttpMethod.Put, $"{Contacts(partyId)}/{contactId}", request);

    public Task<ApiResult<ActivityPage>> GetActivitiesAsync(Guid partyId, int skip) =>
        api.GetAsync<ActivityPage>($"{Activities(partyId)}?skip={skip}&take={ActivityLimits.PageSize}");

    public Task<ApiResult<ActivityInfo>> CreateActivityAsync(Guid partyId, SaveActivityRequest request) =>
        api.SendAsync<ActivityInfo>(HttpMethod.Post, Activities(partyId), request);

    public Task<ApiResult<ActivityInfo>> UpdateActivityAsync(Guid partyId, Guid activityId, SaveActivityRequest request) =>
        api.SendAsync<ActivityInfo>(HttpMethod.Put, $"{Activities(partyId)}/{activityId}", request);

    public Task<ApiResult> DeleteActivityAsync(Guid partyId, Guid activityId, DeleteActivityRequest request) =>
        api.SendAsync(HttpMethod.Delete, $"{Activities(partyId)}/{activityId}", request);

    public Task<ApiResult<QuoteDetail>> GetQuoteAsync(Guid id) => api.GetAsync<QuoteDetail>($"{Quotes}/{id}", notFound: "Teklif bulunamadı.");

    public Task<ApiResult<QuoteDefaults>> GetQuoteDefaultsAsync() => api.GetAsync<QuoteDefaults>($"{Quotes}/defaults");

    public Task<ApiResult<QuoteDetail>> CreateQuoteAsync(SaveQuoteRequest request) => api.SendAsync<QuoteDetail>(HttpMethod.Post, Quotes, request);

    public Task<ApiResult<QuoteDetail>> SaveQuoteDraftAsync(Guid id, SaveQuoteRequest request) =>
        api.SendAsync<QuoteDetail>(HttpMethod.Put, $"{Quotes}/{id}/draft", request);

    private const string Quotes = "api/quotes";

    private static string Contacts(Guid partyId) => $"api/crm/parties/{partyId}/contacts";

    private static string Activities(Guid partyId) => $"api/crm/parties/{partyId}/activities";

    public Task<ApiResult<QuoteDetail>> SendQuoteAsync(Guid quoteId, QuoteActionRequest request) =>
        api.SendAsync<QuoteDetail>(HttpMethod.Post, $"api/quotes/{quoteId}/send", request);

    public Task<ApiResult<QuoteDetail>> ReviseQuoteAsync(Guid quoteId, QuoteActionRequest request) =>
        api.SendAsync<QuoteDetail>(HttpMethod.Post, $"api/quotes/{quoteId}/revisions", request);

    public Task<ApiResult<QuoteDetail>> DiscardQuoteDraftAsync(Guid quoteId, QuoteActionRequest request) =>
        api.SendAsync<QuoteDetail>(HttpMethod.Delete, $"api/quotes/{quoteId}/draft", request);

    public Task<ApiResult<QuoteDetail>> CloseQuoteAsync(Guid quoteId, CloseQuoteRequest request) =>
        api.SendAsync<QuoteDetail>(HttpMethod.Post, $"api/quotes/{quoteId}/close", request);

    public Task<ApiResult<QuoteDetail>> ReopenQuoteAsync(Guid quoteId, QuoteActionRequest request) =>
        api.SendAsync<QuoteDetail>(HttpMethod.Post, $"api/quotes/{quoteId}/reopen", request);

    public Task<ApiResult<QuoteDetail>> OrderQuoteAsync(Guid quoteId, OrderQuoteRequest request) =>
        api.SendAsync<QuoteDetail>(HttpMethod.Post, $"api/quotes/{quoteId}/orders", request);

    public Task<ApiResult<QuoteDetail>> CompleteQuoteOrderAsync(Guid quoteId, Guid quoteOrderId) =>
        api.SendAsync<QuoteDetail>(HttpMethod.Post, $"api/quotes/{quoteId}/orders/{quoteOrderId}/complete", new { });

    public Task<ApiResult<QuoteDetail>> TieQuoteLineAsync(Guid quoteId, Guid lineId, TieQuoteLineRequest request) =>
        api.SendAsync<QuoteDetail>(HttpMethod.Put, $"api/quotes/{quoteId}/lines/{lineId}/card", request);

    // ---- The PDF and Teklif Ayarları (CRM-06)

    public Task<ApiResult<ExcelFile>> GetQuotePdfAsync(Guid quoteId, int revisionNo) =>
        api.FileAsync($"api/quotes/{quoteId}/revisions/{revisionNo}/pdf", fallbackName: "teklif.pdf");

    public Task<ApiResult<QuoteSettingsInfo>> GetQuoteSettingsAsync() => api.GetAsync<QuoteSettingsInfo>("api/quotes/settings");

    public Task<ApiResult<QuoteSettingsInfo>> SaveQuoteSettingsAsync(SaveQuoteSettingsRequest request) =>
        api.SendAsync<QuoteSettingsInfo>(HttpMethod.Put, "api/quotes/settings", request);

    public Task<ApiResult<ExcelFile>> GetSampleQuotePdfAsync(SaveQuoteSettingsRequest request) =>
        api.FileAsync("api/quotes/settings/sample", JsonContent.Create(request), "ornek-teklif.pdf");

    public Task<ApiResult<QuoteRevisionInfo>> GetQuoteRevisionAsync(Guid quoteId, int no) =>
        api.GetAsync<QuoteRevisionInfo>($"api/quotes/{quoteId}/revisions/{no}", notFound: "Revizyon bulunamadı.");

    public Task<ApiResult<CustomerDiscountsInfo>> GetCustomerDiscountsAsync(Guid partyId) =>
        api.GetAsync<CustomerDiscountsInfo>($"api/crm/parties/{partyId}/discounts", notFound: "Cari kartı bulunamadı.");

    public Task<ApiResult<CustomerDiscountsInfo>> SaveCustomerDiscountsAsync(Guid partyId, SaveCustomerDiscountsRequest request) =>
        api.SendAsync<CustomerDiscountsInfo>(HttpMethod.Put, $"api/crm/parties/{partyId}/discounts", request);

    public Task<ApiResult<IReadOnlyList<QuoteCardDiscount>>> GetQuoteDiscountsAsync(QuoteDiscountsRequest request) =>
        api.SendAsync<IReadOnlyList<QuoteCardDiscount>>(HttpMethod.Post, "api/quotes/discounts", request);

    public Task<ApiResult<QuoteListPage>> ListQuotesAsync(QuoteListQuery query) => api.GetAsync<QuoteListPage>($"api/quotes?{query.ToQueryString()}");

    public Task<ApiResult<IReadOnlyList<QuoteStatusCount>>> CountQuotesAsync(Guid partyId) => api.GetListAsync<QuoteStatusCount>($"api/quotes/counts?partyId={partyId}");

    public Task<ApiResult<IReadOnlyList<QuotePreparer>>> GetQuotePreparersAsync() => api.GetListAsync<QuotePreparer>("api/quotes/preparers");
}
