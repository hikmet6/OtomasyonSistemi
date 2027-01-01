using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Identity.Persistence;

/// <summary>
/// A browser or app an administrator has approved, or is asked to approve (GLOSSARY: Kayıtlı Cihaz).
/// Its <see cref="Kind"/> is the channel of every request that comes from it.
/// </summary>
internal sealed class RegisteredDevice : IAuditable
{
    public Guid Id { get; set; }

    /// <summary>Chosen at approval; empty while pending.</summary>
    public string? Name { get; set; }

    /// <summary>
    /// Of a browser Phone or Computer once approved and None while pending; of the desktop app DesktopApp from its registration on,
    /// which no approval gives or takes.
    /// </summary>
    public Channels Kind { get; set; }

    /// <summary>The location (Lokasyon) the device stands in; checked against the Organization module's locations when the device is approved.</summary>
    public Guid? BranchId { get; set; }

    public DeviceStatus Status { get; set; }

    /// <summary>When false, only <see cref="AllowedUsers"/> may use the device.</summary>
    public bool AllowAllUsers { get; set; }

    /// <summary>
    /// Who signed in first on the device, which registered it; of a waiting one the administrator who signed in since, as the way
    /// back in on the server approves a device for its administrator alone (T1-18).
    /// </summary>
    public Guid? RequestedByUserId { get; set; }

    /// <summary>Only to help people recognise the device; never decides the channel.</summary>
    public string? UserAgent { get; set; }

    /// <summary>The last sign-in attempt with a correct password.</summary>
    public DateTimeOffset? LastSeenAt { get; set; }

    public List<RegisteredDeviceUser> AllowedUsers { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>A user a device is limited to.</summary>
internal sealed class RegisteredDeviceUser : IAuditable
{
    public Guid DeviceId { get; set; }

    public Guid UserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}
