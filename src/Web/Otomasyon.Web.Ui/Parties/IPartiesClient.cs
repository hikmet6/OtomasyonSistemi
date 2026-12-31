using MudBlazor;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Parties;

/// <summary>
/// The Parties module's API as the screens use it. The web client implements it over HTTP; the future
/// desktop app supplies its own. Every call returns a result instead of throwing.
/// </summary>
public interface IPartiesClient
{
    /// <summary>
    /// The Cariler list: the cards by code, or those a search of at least 3 characters finds, at most <see cref="PartyLists.Parties"/>.
    /// Tax number and phone are filled as in <see cref="SearchAsync"/>; <paramref name="role"/> is one of <see cref="PartyRoles"/>.
    /// </summary>
    Task<ApiResult<IReadOnlyList<PartyListItem>>> ListAsync(string? query, string? role = null);

    /// <summary>
    /// The cards by code when <paramref name="query"/> is null, otherwise the suggestions for it (at least 3 characters).
    /// Tax number and phone are filled only for holders of the details or manage permission.
    /// <paramref name="role"/> (<see cref="PartyRoles"/>) keeps the cards of that role only (issue 11);
    /// <paramref name="activeOnly"/> leaves out passive cards, before the suggestions are counted.
    /// </summary>
    Task<ApiResult<IReadOnlyList<PartyListItem>>> SearchAsync(string? query, string? role = null, bool activeOnly = false);

    /// <summary>The full card; without the details or manage permission its personal fields are null.</summary>
    Task<ApiResult<PartySummary>> GetAsync(Guid id);

    /// <summary>"Perakende", the customer nobody asks the name of (T2-08); refused when the card may not be sold to.</summary>
    Task<ApiResult<PartyListItem>> GetRetailAsync();

    Task<ApiResult<PartySummary>> CreateAsync(SavePartyRequest request);

    Task<ApiResult<PartySummary>> UpdateAsync(Guid id, SavePartyRequest request);

    /// <summary>"Müşteriye çevir": the candidate becomes a customer, whatever else was changed on the card meanwhile; refused when it is no candidate any more.</summary>
    Task<ApiResult<PartySummary>> MakeCustomerAsync(Guid id);
}

/// <summary>"Müşteriye çevir" (CRM-02), as the Cariler list and the company card word it.</summary>
public static class CandidateTexts
{
    public const string Candidate = "Aday";
    public const string MakeCustomer = "Müşteriye çevir";
    public const string Made = "Cari artık müşteri.";
    public const string WasCustomer = "Müşteri olmuş bir cari yeniden aday yapılamaz.";

    public static async Task<bool> ConfirmAsync(IDialogService dialogs, string title) =>
        await dialogs.ShowMessageBoxAsync(MakeCustomer, $"{title} müşteri yapılsın mı? Müşteri yeniden aday yapılamaz.", yesText: MakeCustomer, cancelText: "Vazgeç") == true;
}

/// <summary>Turkish names for the party kinds.</summary>
public static class PartyNames
{
    public static readonly IReadOnlyList<PartyKind> Kinds = [PartyKind.Company, PartyKind.Individual];

    public static string KindOf(PartyKind kind) => kind switch
    {
        PartyKind.Company => "Firma",
        PartyKind.Individual => "Şahıs",
        _ => string.Empty,
    };
}
