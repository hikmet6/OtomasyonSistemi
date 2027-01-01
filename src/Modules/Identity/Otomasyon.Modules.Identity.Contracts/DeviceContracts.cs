namespace Otomasyon.Modules.Identity.Contracts;

/// <summary>Where a registered device stands (GLOSSARY: Kayıtlı Cihaz).</summary>
public enum DeviceStatus
{
    /// <summary>Signed in once with a valid password; waits for an administrator.</summary>
    Pending = 1,

    /// <summary>An administrator chose its kind; its channel applies to its users' requests.</summary>
    Approved = 2,

    /// <summary>Taken out of use; its sessions fail their next request.</summary>
    Revoked = 3,
}

/// <summary>A user by id and names, as shown on a device.</summary>
public sealed record UserReference(Guid Id, string UserName, string FullName);

/// <summary>
/// A registered device as administrators see it. <see cref="Kind"/> is the channel its requests count
/// as once approved (Phone or Computer for a browser, None while it is pending; DesktopApp for the desktop app, from the start).
/// <see cref="UserAgent"/> only helps people recognise the device; it never decides the channel.
/// </summary>
public sealed record RegisteredDeviceSummary(
    Guid Id,
    string? Name,
    Channels Kind,
    Guid? BranchId,
    DeviceStatus Status,
    bool AllowAllUsers,
    IReadOnlyList<UserReference> AllowedUsers,
    UserReference? RequestedBy,
    string? UserAgent,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastSeenAt,
    DateTimeOffset? UpdatedAt);

/// <summary>
/// The device the caller's request comes from (<c>GET /api/devices/current</c>, issue 08): its name, kind and location,
/// when it is approved and open to the caller; every field null otherwise. The search screens start from its location.
/// </summary>
public sealed record CurrentDeviceResponse(Guid? DeviceId, string? Name, Channels Kind, Guid? BranchId);

/// <summary>
/// Approves a device, or changes an approved one: its name, kind (Phone or Computer; of the desktop app's device DesktopApp and
/// nothing else), optional location and who may use it (everyone, or only <see cref="AllowedUserIds"/>). <see cref="Opened"/> is the device as the
/// editor opened it; when a colleague has approved, revoked or changed it since, the save is refused with 409. The time a device
/// was last seen is no such change.
/// </summary>
public sealed record ApproveDeviceRequest(
    string Name,
    Channels Kind,
    Guid? BranchId,
    bool AllowAllUsers,
    IReadOnlyList<Guid>? AllowedUserIds = null,
    DeviceSettings? Opened = null);

/// <summary>What people decide about a device: where it stands and what its editor changes.</summary>
public sealed record DeviceSettings(
    DeviceStatus Status,
    string? Name,
    Channels Kind,
    Guid? BranchId,
    bool AllowAllUsers,
    IReadOnlyList<Guid> AllowedUserIds);

/// <summary>Extra members of the sign-in endpoint's 403 problem response.</summary>
public static class LoginProblem
{
    /// <summary>
    /// Present when the device is not approved: the <see cref="DeviceStatus"/> name (<c>Pending</c> or
    /// <c>Revoked</c>), so the client can show the "Cihaz onay bekliyor" screen.
    /// </summary>
    public const string DeviceStatus = "deviceStatus";

    /// <summary>
    /// Beside <see cref="DeviceStatus"/> in an answer to the desktop app: the token the waiting or revoked device is known by, for its
    /// next sign-in. A browser has its device cookie for that.
    /// </summary>
    public const string DeviceToken = "deviceToken";
}
