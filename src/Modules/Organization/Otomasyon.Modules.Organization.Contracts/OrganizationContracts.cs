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
    bool HasReservedArea,
    byte[]? RowVersion = null);

public sealed record CreateBranchRequest(
    string Code,
    string Name,
    BranchType Type,
    IReadOnlyList<string>? AllowedIpRanges = null,
    bool HasReservedArea = false);

/// <summary>
/// Changes a location; its code never changes. <see cref="RowVersion"/> is the version the editor opened; when the location
/// has changed since, the update is refused with 409.
/// </summary>
public sealed record UpdateBranchRequest(
    string Name,
    BranchType Type,
    IReadOnlyList<string>? AllowedIpRanges = null,
    bool HasReservedArea = false,
    byte[]? RowVersion = null);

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

    /// <summary>Its name as its papers say it (the head of a delivery slip, T2-04).</summary>
    Task<string> GetCompanyNameAsync(CancellationToken cancellationToken = default);
}

/// <summary>Permission keys owned by the Organization module.</summary>
public static class OrganizationPermissions
{
    public const string BranchesView = "Organization.Branches.View";
    public const string BranchesManage = "Organization.Branches.Manage";

    /// <summary>Changes the company's own data and logo; reading them is open to every signed-in user.</summary>
    public const string CompanyManage = "Organization.Company.Manage";

    /// <summary>Enters the general rates and sees who entered which; the newest ones are open to every signed-in user.</summary>
    public const string RatesManage = "Organization.Rates.Manage";
}

/// <summary>
/// Told about a location right after it is saved, so another module can set up what every location needs (the
/// Inventory module opens its special areas). A plain hook, not an event bus: handlers run in the creating request,
/// a failing handler is logged and the location is still created, so each handler must also repair itself
/// (the Inventory module fills in missing areas at startup and when a location's bins are listed).
/// </summary>
public interface IBranchCreatedHandler
{
    Task HandleAsync(BranchInfo branch, CancellationToken cancellationToken);
}
