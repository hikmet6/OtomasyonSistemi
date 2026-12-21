using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Persistence;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Identity.Devices;

/// <summary>Registers the devices people sign in from.</summary>
internal sealed class DeviceRegistry(
    IdentityModuleDbContext db, DeviceCookie cookie, UserManager<AppUser> users, TimeProvider clock, ILiveSignals live)
{
    public const string FirstDeviceName = "İlk yönetici cihazı";

    private const int UserAgentLength = 512;

    /// <summary>
    /// The device a sign-in with a correct password comes from. A browser without a genuine device
    /// cookie gets a new pending device and its cookie. While no device is approved at all, an
    /// administrator's device, pending or revoked, is approved at once as a computer open to everyone:
    /// that starts the first setup and recovers a system whose every device was revoked.
    /// </summary>
    public async Task<RegisteredDevice> ForSignInAsync(AppUser user, string? userAgent, CancellationToken cancellationToken)
    {
        var device = cookie.DeviceId is { } id ? await db.RegisteredDevices.FindAsync([id], cancellationToken) : null;
        if (device is null)
        {
            device = new RegisteredDevice
            {
                Id = Guid.CreateVersion7(),
                Status = DeviceStatus.Pending,
                RequestedByUserId = user.Id,
                UserAgent = string.IsNullOrWhiteSpace(userAgent) ? null : userAgent[..Math.Min(userAgent.Length, UserAgentLength)],
            };
            db.RegisteredDevices.Add(device);
        }

        device.LastSeenAt = clock.GetUtcNow();
        var status = db.Entry(device).State == EntityState.Added ? (DeviceStatus?)null : device.Status;

        if (device.Status != DeviceStatus.Approved
            && !await db.RegisteredDevices.AnyAsync(d => d.Status == DeviceStatus.Approved, cancellationToken)
            && await AdministratorGuard.IsAdministratorAsync(users, user))
        {
            device.Status = DeviceStatus.Approved;
            device.Kind = Channels.Computer;
            device.Name ??= FirstDeviceName;
            device.AllowAllUsers = true;
        }

        await db.SaveChangesAsync(cancellationToken);

        // Written again on every sign-in, so the cookie of a device in use never runs out.
        cookie.Issue(device.Id);
        if (status != device.Status)
        {
            // A new device waiting for approval (or the first one approved at once): the Cihazlar screen and the bell (issue 17).
            // After the cookie, so even a publisher that broke its never-throw promise cannot leave a saved device without
            // its cookie (review 17 engine M-4).
            live.Publish(new LiveSignal(LiveTopic.Devices, [], [], [], device.Id));
        }
        return device;
    }
}
