namespace Otomasyon.Modules.Identity.Contracts;

/// <summary>
/// The way back in when no administrator can sign in (T1-18): for whoever has access to the server, through the host's
/// <c>admin</c> command and never through the API. It only acts on members of the Yönetici role and on their waiting devices;
/// everything else is theirs to do in the application. A change stamps when it was made and, as nobody is signed in, no user.
/// </summary>
public interface IAdministratorRecovery
{
    /// <summary>What keeps the other methods from working: no database, or one this version has not brought up to date. Null: nothing.</summary>
    Task<string?> ProblemAsync(CancellationToken cancellationToken = default);

    Task<RecoveryStatus> StatusAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Approves a waiting device that an administrator signed in from, as <paramref name="kind"/> and for that administrator alone.
    /// The desktop app's device is that kind and no other, and a browser's never is.
    /// </summary>
    Task<RecoveryResult> ApproveDeviceAsync(Guid deviceId, Channels kind, CancellationToken cancellationToken = default);

    /// <summary>Lifts "Yalnızca işyeri ağından".</summary>
    Task<RecoveryResult> ClearWorkNetworkAsync(string userName, CancellationToken cancellationToken = default);

    /// <summary>Makes the administrator active again and lifts what wrong passwords did on every device.</summary>
    Task<RecoveryResult> ActivateAsync(string userName, CancellationToken cancellationToken = default);

    /// <summary>Sets a new password by the usual rules, lifts what wrong passwords did on every device and ends the open sessions.</summary>
    Task<RecoveryResult> ResetPasswordAsync(string userName, string newPassword, CancellationToken cancellationToken = default);
}

public enum RecoveryOutcome
{
    /// <summary>Refused; nothing was changed.</summary>
    Refused = 0,

    /// <summary>It was already so; at most wrong passwords that kept nobody out were forgotten.</summary>
    Unchanged = 1,

    Changed = 2,
}

/// <summary>How it ended, and in Turkish what was done or why not.</summary>
public sealed record RecoveryResult(RecoveryOutcome Outcome, string Message);

/// <summary>Every member of the Yönetici role, and the devices that are approved or wait for it.</summary>
public sealed record RecoveryStatus(IReadOnlyList<RecoveryAdministrator> Administrators, IReadOnlyList<RecoveryDevice> Devices);

/// <param name="Refusals">Where too many wrong passwords keep the administrator out now; empty when nowhere.</param>
public sealed record RecoveryAdministrator(
    string UserName, string FullName, bool IsActive, IReadOnlyList<RecoveryRefusal> Refusals, bool WorkNetworkOnly);

/// <summary>A device on which too many wrong passwords came for a user, who is refused there until then, also with the right one.</summary>
/// <param name="DeviceId">Null for every approved device: too many came over all of them together.</param>
public sealed record RecoveryRefusal(Guid? DeviceId, string? DeviceName, DateTimeOffset Until);

/// <param name="UserNames">Who may use it; empty when everybody may, or while it waits.</param>
public sealed record RecoveryDevice(
    Guid Id,
    DeviceStatus Status,
    string? Name,
    Channels Kind,
    string? RequestedBy,
    IReadOnlyList<string> UserNames,
    string? UserAgent,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastSeenAt);
