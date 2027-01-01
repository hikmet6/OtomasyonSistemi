namespace Otomasyon.Modules.Identity.Contracts;

/// <summary>
/// Who a live connection is (issue 17, K6): the signed-in user, the registered device the connection came from, and the
/// user's security stamp at that moment (a password reset or a deactivation changes it). <see cref="DesktopSessionId"/> is the
/// session of a connection of the desktop app, and null for a browser's.
/// </summary>
public sealed record LiveIdentity(Guid UserId, Guid DeviceId, string SecurityStamp, Guid? DesktopSessionId = null);

/// <summary>
/// What a live connection may see now (issue 17, K6): whether its session still stands (user active, same stamp, device
/// approved and open to the user, the login permission), the permissions on the device's channel, and the locations the
/// user can see.
/// </summary>
public sealed record LiveAccess(bool SignedIn, IReadOnlySet<string> Permissions, IReadOnlySet<Guid> BranchIds)
{
    /// <summary>The session is over: the connection is cut.</summary>
    public static LiveAccess SignedOut { get; } = new(false, new HashSet<string>(StringComparer.Ordinal), new HashSet<Guid>());

    public bool Has(string permissionKey) => SignedIn && Permissions.Contains(permissionKey);
}

/// <summary>
/// The Identity module's answer to the live hub (issue 17, K5 and K6). <see cref="IdentifyAsync"/> runs inside the
/// connecting request (its session and device); <see cref="ReadAsync"/> runs outside any request and reads fresh, so
/// the hub can check again before it sends.
/// </summary>
public interface ILiveAccess
{
    /// <summary>The connecting request's user, device and stamp; null without a session or a genuine device.</summary>
    Task<LiveIdentity?> IdentifyAsync(CancellationToken cancellationToken = default);

    Task<LiveAccess> ReadAsync(LiveIdentity identity, CancellationToken cancellationToken = default);
}
