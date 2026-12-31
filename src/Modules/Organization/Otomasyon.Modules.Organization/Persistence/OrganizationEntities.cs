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
