using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Crm;

/// <summary>
/// The Crm module's API as the screens use it. The web client implements it over HTTP; the future
/// desktop app supplies its own. Every call returns a result instead of throwing.
/// </summary>
public interface ICrmClient
{
    /// <summary>Every contact person of the company, the active ones first; the personal fields are null without the permission.</summary>
    Task<ApiResult<IReadOnlyList<ContactInfo>>> GetContactsAsync(Guid partyId);

    Task<ApiResult<ContactInfo>> CreateContactAsync(Guid partyId, SaveContactRequest request);

    Task<ApiResult<ContactInfo>> UpdateContactAsync(Guid partyId, Guid contactId, SaveContactRequest request);

    /// <summary>The activities after the first <paramref name="skip"/>, the newest first: at most <see cref="ActivityLimits.PageSize"/>.</summary>
    Task<ApiResult<ActivityPage>> GetActivitiesAsync(Guid partyId, int skip);

    Task<ApiResult<ActivityInfo>> CreateActivityAsync(Guid partyId, SaveActivityRequest request);

    Task<ApiResult<ActivityInfo>> UpdateActivityAsync(Guid partyId, Guid activityId, SaveActivityRequest request);

    Task<ApiResult> DeleteActivityAsync(Guid partyId, Guid activityId, DeleteActivityRequest request);

    /// <summary>A quote with its current revision.</summary>
    Task<ApiResult<QuoteDetail>> GetQuoteAsync(Guid id);

    /// <summary>What a new quote starts with.</summary>
    Task<ApiResult<QuoteDefaults>> GetQuoteDefaultsAsync();

    /// <summary>The same form under the same key answers the quote it made before.</summary>
    Task<ApiResult<QuoteDetail>> CreateQuoteAsync(SaveQuoteRequest request);

    /// <summary>Replaces what the open draft says; refused when it changed since the version in the request.</summary>
    Task<ApiResult<QuoteDetail>> SaveQuoteDraftAsync(Guid id, SaveQuoteRequest request);

    /// <summary>Marks the draft as sent (Gönderildi olarak işaretle), which locks it for good; the version is the revision's. The program sends no e-mail.</summary>
    Task<ApiResult<QuoteDetail>> SendQuoteAsync(Guid quoteId, QuoteActionRequest request);

    /// <summary>Opens the next revision as a draft with what is still open (Revize et); the version is the quote's.</summary>
    Task<ApiResult<QuoteDetail>> ReviseQuoteAsync(Guid quoteId, QuoteActionRequest request);

    /// <summary>Deletes the draft beside a sent revision (Taslağı sil); the version is the revision's.</summary>
    Task<ApiResult<QuoteDetail>> DiscardQuoteDraftAsync(Guid quoteId, QuoteActionRequest request);

    /// <summary>Closes it as lost or as closed (Kapat); the version is the quote's.</summary>
    Task<ApiResult<QuoteDetail>> CloseQuoteAsync(Guid quoteId, CloseQuoteRequest request);

    /// <summary>Opens a closed quote again (Yeniden aç); the version is the quote's.</summary>
    Task<ApiResult<QuoteDetail>> ReopenQuoteAsync(Guid quoteId, QuoteActionRequest request);

    /// <summary>
    /// Makes an order of the chosen lines (Siparişe çevir); the version is the quote's. After EVERY answer that is not 200 the
    /// quote is read again, and what was typed is kept: a refusal by the stock side moved the version too, and after a lost answer the order may be there
    /// or be pending (<see cref="QuoteDetail.PendingOrder"/>). The key stays the same as long as the form does.
    /// </summary>
    Task<ApiResult<QuoteDetail>> OrderQuoteAsync(Guid quoteId, OrderQuoteRequest request);

    /// <summary>Completes an order that was cut (Tamamla), by <see cref="QuoteOrderInfo.Id"/>; it may be sent again.</summary>
    Task<ApiResult<QuoteDetail>> CompleteQuoteOrderAsync(Guid quoteId, Guid quoteOrderId);

    /// <summary>Ties a free-text line of the sent revision to a card, or unties it; the version is the quote's.</summary>
    Task<ApiResult<QuoteDetail>> TieQuoteLineAsync(Guid quoteId, Guid lineId, TieQuoteLineRequest request);

    // ---- The PDF and Teklif Ayarları (CRM-06)

    /// <summary>The PDF of a revision: the kept file of a sent one, a fresh one marked TASLAK of a draft.</summary>
    Task<ApiResult<ExcelFile>> GetQuotePdfAsync(Guid quoteId, int revisionNo);

    Task<ApiResult<QuoteSettingsInfo>> GetQuoteSettingsAsync();

    Task<ApiResult<QuoteSettingsInfo>> SaveQuoteSettingsAsync(SaveQuoteSettingsRequest request);

    /// <summary>An invented quote with these settings as a PDF; nothing is saved.</summary>
    Task<ApiResult<ExcelFile>> GetSampleQuotePdfAsync(SaveQuoteSettingsRequest request);

    /// <summary>One revision of a quote by its number, to read an old one.</summary>
    Task<ApiResult<QuoteRevisionInfo>> GetQuoteRevisionAsync(Guid quoteId, int no);

    // ---- The discounts of a customer (CRM-11)

    Task<ApiResult<CustomerDiscountsInfo>> GetCustomerDiscountsAsync(Guid partyId);

    Task<ApiResult<CustomerDiscountsInfo>> SaveCustomerDiscountsAsync(Guid partyId, SaveCustomerDiscountsRequest request);

    /// <summary>What these cards start with on a quote of the customer; a card without a discount is not in the answer.</summary>
    Task<ApiResult<IReadOnlyList<QuoteCardDiscount>>> GetQuoteDiscountsAsync(QuoteDiscountsRequest request);

    /// <summary>One page of the quotes under the filters, the newest first.</summary>
    Task<ApiResult<QuoteListPage>> ListQuotesAsync(QuoteListQuery query);

    /// <summary>How many quotes of the customer stand at each status; a status without one is left out.</summary>
    Task<ApiResult<IReadOnlyList<QuoteStatusCount>>> CountQuotesAsync(Guid partyId);

    /// <summary>Everybody who wrote a quote, for the filter.</summary>
    Task<ApiResult<IReadOnlyList<QuotePreparer>>> GetQuotePreparersAsync();
}
