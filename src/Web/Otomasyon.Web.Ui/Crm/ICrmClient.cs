using Otomasyon.Modules.Crm.Contracts;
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
    /// Makes an order of the chosen lines (Siparişe çevir); the version is the quote's. After a failure that is no refusal the quote is
    /// read again: the order may be pending (<see cref="QuoteDetail.PendingOrder"/>).
    /// </summary>
    Task<ApiResult<QuoteDetail>> OrderQuoteAsync(Guid quoteId, OrderQuoteRequest request);

    /// <summary>Completes an order that was cut (Tamamla), by <see cref="QuoteOrderInfo.Id"/>; it may be sent again.</summary>
    Task<ApiResult<QuoteDetail>> CompleteQuoteOrderAsync(Guid quoteId, Guid quoteOrderId);

    /// <summary>Ties a free-text line of the sent revision to a card, or unties it; the version is the quote's.</summary>
    Task<ApiResult<QuoteDetail>> TieQuoteLineAsync(Guid quoteId, Guid lineId, TieQuoteLineRequest request);

    /// <summary>One page of the quotes under the filters, the newest first.</summary>
    Task<ApiResult<QuoteListPage>> ListQuotesAsync(QuoteListQuery query);

    /// <summary>How many quotes of the customer stand at each status; a status without one is left out.</summary>
    Task<ApiResult<IReadOnlyList<QuoteStatusCount>>> CountQuotesAsync(Guid partyId);

    /// <summary>Everybody who wrote a quote, for the filter.</summary>
    Task<ApiResult<IReadOnlyList<QuotePreparer>>> GetQuotePreparersAsync();
}
