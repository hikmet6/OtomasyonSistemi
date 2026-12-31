namespace Otomasyon.Modules.Identity.Contracts;

/// <summary>What a user may do at one location; Operate includes View.</summary>
public enum BranchAccessLevel
{
    View = 1,
    Operate = 2,
}

/// <summary>One location a user has access to, and how far it goes.</summary>
public sealed record UserBranchAccessEntry(Guid BranchId, BranchAccessLevel Level);

/// <summary>
/// Replaces all of a user's location access; locations not listed are removed. <see cref="Opened"/> is the access the screen
/// read; when it is other by now, the save is refused with 409.
/// </summary>
public sealed record SetUserBranchAccessRequest(IReadOnlyList<UserBranchAccessEntry> Access, IReadOnlyList<UserBranchAccessEntry>? Opened = null);

/// <summary>
/// What other modules ask about a user's access to a location (ADR 0001). Members of the
/// administrator role may operate at every location; an inactive or unknown user has no access.
/// </summary>
public interface IBranchAccess
{
    Task<bool> CanViewAsync(Guid userId, Guid branchId, CancellationToken cancellationToken = default);

    Task<bool> CanOperateAsync(Guid userId, Guid branchId, CancellationToken cancellationToken = default);

    /// <summary>Every location the user may see, with how far the access goes, in one call (an administrator: all, Operate).</summary>
    Task<IReadOnlyList<UserBranchAccessEntry>> ListAsync(Guid userId, CancellationToken cancellationToken = default);
}
