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
}
