namespace Otomasyon.Modules.Parties.Contracts;

/// <summary>Whether a party (Cari) is a company (Firma) or an individual (Şahıs).</summary>
public enum PartyKind
{
    Company = 1,
    Individual = 2,
}

/// <summary>A party card (Cari) as the screens and search suggestions show it.</summary>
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
    DateTimeOffset? UpdatedAt);

/// <summary>
/// Creates or changes a party card. <see cref="TaxNumber"/> is a 10-digit VKN or an 11-digit TCKN, both
/// checked by their official check digits; a company (Firma) can only have a VKN.
/// </summary>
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
    bool IsActive = true);

/// <summary>Permission keys owned by the Parties module.</summary>
public static class PartiesPermissions
{
    public const string PartiesView = "Parties.Parties.View";
    public const string PartiesManage = "Parties.Parties.Manage";
}

public static class PartySearch
{
    /// <summary>The search answers only for this many characters or more.</summary>
    public const int MinLength = 3;
}

/// <summary>The few facts other modules may know about a party; no tax number, phone or address.</summary>
public sealed record PartyReference(Guid Id, string Code, string Name, bool IsSupplier, bool IsActive);

/// <summary>What other modules ask about parties (ADR 0001); they never read the module's tables.</summary>
public interface IPartyDirectory
{
    Task<PartyReference?> FindAsync(Guid id, CancellationToken cancellationToken = default);
}
