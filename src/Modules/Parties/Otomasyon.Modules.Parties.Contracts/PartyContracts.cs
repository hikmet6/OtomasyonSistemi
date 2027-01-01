using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Parties.Contracts;

/// <summary>Whether a party (Cari) is a company (Firma) or an individual (Şahıs).</summary>
public enum PartyKind
{
    Company = 1,
    Individual = 2,
}

/// <summary>
/// A full party card (Cari). Callers without <see cref="PartiesPermissions.PartiesDetails"/> or
/// <see cref="PartiesPermissions.PartiesManage"/> get it with the tax number, tax office, phone, e-mail and address null.
/// </summary>
public sealed record PartySummary(
    Guid Id,
    string Code,
    string Title,
    PartyKind Kind,
    string? TaxNumber,
    string? TaxOffice,
    string? Phone,
    string? Email,
    string? Address,
    bool IsCustomer,
    bool IsSupplier,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt,
    byte[]? RowVersion = null,
    bool IsCandidate = false,
    bool WasCustomer = false)
{
    private readonly VersionBytes version = new(RowVersion);

    /// <summary>What an edit window sends back as the version it opened.</summary>
    public byte[]? RowVersion { get => version.Bytes; init => version = new(value); }
}

/// <summary>
/// A party as lists and search suggestions show it. <see cref="TaxNumber"/> and <see cref="Phone"/> are personal
/// data (KVKK): they are filled only for callers holding <see cref="PartiesPermissions.PartiesDetails"/> or
/// <see cref="PartiesPermissions.PartiesManage"/>, and null for everyone else.
/// </summary>
public sealed record PartyListItem(
    Guid Id,
    string Code,
    string Title,
    PartyKind Kind,
    bool IsCustomer,
    bool IsSupplier,
    bool IsActive,
    string? TaxNumber = null,
    string? Phone = null,
    bool IsCandidate = false);

/// <summary>
/// Creates or changes a party card. <see cref="TaxNumber"/> is a 10-digit VKN or an 11-digit TCKN, both
/// checked by their official check digits; a company (Firma) can only have a VKN.
/// </summary>
/// <remarks>
/// <see cref="RowVersion"/> is the version the editor opened; when the card has changed since, the update is refused with 409.
/// Without it the save overwrites whatever the card is by then, a customer made meanwhile included.
/// </remarks>
/// <param name="IsCandidate">
/// "Aday müşteri": not a customer yet, so not together with <paramref name="IsCustomer"/>, which ends it. Null leaves the card as it is;
/// a card that was ever a customer never becomes a candidate.
/// </param>
/// <param name="IdempotencyKey">
/// Of a new card, at most 64 characters: the same key again makes no second one but answers the card it made (200), as it stands by then.
/// Without it every request makes a card. An update does not look at it.
/// </param>
public sealed record SavePartyRequest(
    string Title,
    PartyKind Kind,
    string? TaxNumber = null,
    string? TaxOffice = null,
    string? Phone = null,
    string? Email = null,
    string? Address = null,
    bool IsCustomer = false,
    bool IsSupplier = false,
    bool IsActive = true,
    byte[]? RowVersion = null,
    bool? IsCandidate = null,
    string? IdempotencyKey = null);

/// <summary>Permission keys owned by the Parties module.</summary>
public static class PartiesPermissions
{
    public const string PartiesView = "Parties.Parties.View";

    /// <summary>Sees and searches by the tax number, tax office, phone, e-mail and address of a party (personal data under KVKK).</summary>
    public const string PartiesDetails = "Parties.Parties.Details";
    public const string PartiesManage = "Parties.Parties.Manage";

    /// <summary>Issue 13: the Cariler Excel template; on its own the right to write with it.</summary>
    public const string PartiesImport = "Parties.Parties.Import";

    /// <summary>Issue 13: the party list as Excel; the list's view permission is needed too.</summary>
    public const string PartiesExport = "Parties.Parties.Export";
}

public static class PartySearch
{
    /// <summary>The search answers only for this many characters or more.</summary>
    public const int MinLength = 3;
}

/// <summary>
/// The few facts other modules may know about a party; no tax number, phone or address (<see cref="IPartyDirectory.FindAddressAsync"/>). <see cref="IsCustomer"/> comes
/// with a default (issue 11), so existing constructions keep compiling; so does <see cref="IsCandidate"/>, "Aday müşteri".
/// </summary>
public sealed record PartyReference(Guid Id, string Code, string Name, bool IsSupplier, bool IsActive, bool IsCustomer = false, bool IsCandidate = false);

/// <summary>What other modules ask about parties (ADR 0001); they never read the module's tables.</summary>
public interface IPartyDirectory
{
    Task<PartyReference?> FindAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>The parties of the given ids in one query (a list of reservations names its customers); unknown ids are left out.</summary>
    Task<IReadOnlyDictionary<Guid, PartyReference>> FindManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default);

    /// <summary>The parties with these codes (upper-cased with the invariant culture), keyed by code; an unknown code is left out (issue 13: a supplier written by code in Excel).</summary>
    Task<IReadOnlyDictionary<string, PartyReference>> FindByCodesAsync(IReadOnlyCollection<string> codes, CancellationToken cancellationToken = default);

    /// <summary>
    /// "Perakende" (T2-08): the card for a customer who gives no name, opened with the installation. The owner may rename it or
    /// make it passive; it is found by its id, and the caller looks at whether it may be used.
    /// </summary>
    Task<PartyReference?> FindRetailAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The address of a party, null when it has none: personal data (KVKK), for a document addressed to it. The caller sees to it that only
    /// holders of <see cref="PartiesPermissions.PartiesDetails"/> or <see cref="PartiesPermissions.PartiesManage"/> get to see it.
    /// </summary>
    Task<string?> FindAddressAsync(Guid id, CancellationToken cancellationToken = default);
}

/// <summary>How a candidate (Aday) becomes a customer from another module: by the first order made from a quote.</summary>
public interface IPartyConversion
{
    /// <summary>
    /// Makes a candidate a customer; nothing else of the card changes. A customer stays as it is, so the call may be repeated. A card
    /// that is neither (the owner chose "Müşteri değil") is not touched. An edit of the card at the same moment is kept and never throws.
    /// </summary>
    Task<PartyConversionResult> MakeCustomerAsync(Guid id, CancellationToken cancellationToken = default);
}

/// <param name="Party">The card as it is after the call; null only when it is <see cref="PartyConversionOutcome.NotFound"/>.</param>
public sealed record PartyConversionResult(PartyConversionOutcome Outcome, PartyReference? Party = null);

public enum PartyConversionOutcome
{
    /// <summary>The card is a customer: made one now, or one already.</summary>
    Customer,

    /// <summary>Neither a candidate nor a customer; left as it is.</summary>
    NotCandidate,

    NotFound,
}

/// <summary>The role filter of the party search (<c>GET /api/parties?role=</c>).</summary>
public static class PartyRoles
{
    public const string Customer = "customer";
    public const string Supplier = "supplier";

    /// <summary>"Aday müşteri" only.</summary>
    public const string Candidate = "candidate";

    /// <summary>Whom a quote may be written for: a customer or a candidate.</summary>
    public const string Quotable = "quotable";

    /// <summary>
    /// Every card but a candidate that was never a supplier: the filter of a report, where such a card has no record. A candidate that
    /// is or once was a supplier may have receipts, so it is among them.
    /// </summary>
    public const string Recorded = "recorded";
}
