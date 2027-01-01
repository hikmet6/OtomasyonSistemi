using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Organization.Persistence;

/// <summary>The one company (Firma) the installation belongs to; every record carries its id.</summary>
internal sealed class Company : IAuditable
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>What Firma Bilgileri holds beside the name (ADR 0033); there is one from the first start on.</summary>
internal sealed class CompanyProfileRow : IAuditable
{
    public Guid CompanyId { get; set; }

    public string? Address { get; set; }

    public string? Phone { get; set; }

    public string? Email { get; set; }

    public string? Website { get; set; }

    public string? TaxOffice { get; set; }

    public string? TaxNumber { get; set; }

    /// <summary>Moves with every save of the screen, one that changes the name alone too.</summary>
    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>The logo by itself, so what reads the company's data does not carry its bytes. No row: no logo.</summary>
internal sealed class CompanyLogoRow : IAuditable
{
    public Guid CompanyId { get; set; }

    public byte[] Content { get; set; } = [];

    /// <summary>What the bytes proved when they were saved.</summary>
    public string ContentType { get; set; } = string.Empty;

    /// <summary>SHA-256 in lowercase hex.</summary>
    public string ContentHash { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>A location (Lokasyon): the store or a warehouse.</summary>
internal sealed class Branch : IAuditable
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary>Uppercase, unique, never changes.</summary>
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public BranchType Type { get; set; }

    /// <summary>CIDR ranges or single addresses, in the canonical form <see cref="IpRange.Format"/> gives.</summary>
    public List<string> AllowedIpRanges { get; set; } = [];

    /// <summary>Whether the location keeps stock in its Ayrılanlar area.</summary>
    public bool HasReservedArea { get; set; }

    /// <summary>Moves with every edit of the row; the edit window sends back the one it opened.</summary>
    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>A general rate (Genel Kur) somebody entered; only ever added: a wrong one is followed by a new one (ADR 0032).</summary>
internal sealed class GeneralRate
{
    /// <summary>Counts up with the writing: the highest of a currency is the rate that counts.</summary>
    public long Id { get; set; }

    public Guid CompanyId { get; set; }

    public string Currency { get; set; } = string.Empty;

    /// <summary>How many lira one unit of the currency is.</summary>
    public decimal Rate { get; set; }

    public DateTimeOffset EnteredAt { get; set; }

    public Guid? EnteredBy { get; set; }

    public string IdempotencyKey { get; set; } = string.Empty;
}
