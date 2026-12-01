using System.Net;

namespace Otomasyon.Modules.Organization.Contracts;

/// <summary>Whether a location is the store (Merkez) or a warehouse (GLOSSARY: Lokasyon).</summary>
public enum BranchType
{
    Store = 1,
    Warehouse = 2,
}

/// <summary>
/// A location (Lokasyon) as other modules and the screens see it. <see cref="AllowedIpRanges"/> are
/// CIDR ranges (or single addresses) of the location's network; <see cref="HasReservedArea"/> says
/// whether it keeps stock in its Ayrılanlar area.
/// </summary>
public sealed record BranchInfo(
    Guid Id,
    string Code,
    string Name,
    BranchType Type,
    IReadOnlyList<string> AllowedIpRanges,
    bool HasReservedArea);

public sealed record CreateBranchRequest(
    string Code,
    string Name,
    BranchType Type,
    IReadOnlyList<string>? AllowedIpRanges = null,
    bool HasReservedArea = false);

/// <summary>Changes a location; its code never changes.</summary>
public sealed record UpdateBranchRequest(
    string Name,
    BranchType Type,
    IReadOnlyList<string>? AllowedIpRanges = null,
    bool HasReservedArea = false);

/// <summary>What other modules ask about locations (ADR 0001); they never read the module's tables.</summary>
public interface IBranchDirectory
{
    Task<IReadOnlyList<BranchInfo>> ListAsync(CancellationToken cancellationToken = default);

    Task<BranchInfo?> FindAsync(Guid id, CancellationToken cancellationToken = default);

    Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether the address lies in the allowed IP range of any location. Fails closed: false when
    /// <paramref name="address"/> is null or no location has a range.
    /// </summary>
    Task<bool> IsInAnyAllowedNetworkAsync(IPAddress? address, CancellationToken cancellationToken = default);
}

/// <summary>The single company (Firma) every record belongs to.</summary>
public interface ICompanyDirectory
{
    Task<Guid> GetCompanyIdAsync(CancellationToken cancellationToken = default);
}

/// <summary>Permission keys owned by the Organization module.</summary>
public static class OrganizationPermissions
{
    public const string BranchesView = "Organization.Branches.View";
    public const string BranchesManage = "Organization.Branches.Manage";
}
