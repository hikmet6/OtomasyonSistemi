using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Persistence;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Identity.Devices;

/// <summary>Registers the devices people sign in from.</summary>
internal sealed class DeviceRegistry(
    IdentityModuleDbContext db, RequestDevice request, UserManager<AppUser> users, TimeProvider clock, ILiveSignals live)
{
    public const string FirstDeviceName = "İlk yönetici cihazı";

    private const int UserAgentLength = 512;

    /// <summary>
    /// The device a sign-in with a correct password comes from. A browser without a genuine device
    /// cookie gets a new pending device and its cookie, the desktop app without a genuine device token one that is
    /// <see cref="Channels.DesktopApp"/> from the start. While no device is approved at all, an
    /// administrator's device, pending or revoked, is approved at once as a computer (or as the desktop app's) open to everyone:
    /// that starts the first setup and recovers a system whose every device was revoked.
    /// </summary>
    public async Task<RegisteredDevice> ForSignInAsync(AppUser user, string? userAgent, CancellationToken cancellationToken)
    {
        var device = request.Id is { } id ? await db.RegisteredDevices.FindAsync([id], cancellationToken) : null;

        // A browser's device and an app's are made apart and stay so; one that came the other way is not known here.
        if (device is null || (device.Kind == Channels.DesktopApp) != request.IsDesktopApp)
        {
            device = new RegisteredDevice
            {
                Id = Guid.CreateVersion7(),
                Status = DeviceStatus.Pending,
                Kind = request.IsDesktopApp ? Channels.DesktopApp : Channels.None,
                RequestedByUserId = user.Id,
                UserAgent = string.IsNullOrWhiteSpace(userAgent) ? null : userAgent[..Math.Min(userAgent.Length, UserAgentLength)],
            };
            db.RegisteredDevices.Add(device);
        }

        device.LastSeenAt = clock.GetUtcNow();
        var status = db.Entry(device).State == EntityState.Added ? (DeviceStatus?)null : device.Status;

        var requester = device.RequestedByUserId;
        var administrator = device.Status != DeviceStatus.Approved && await AdministratorGuard.IsAdministratorAsync(users, user);

        // On a browser somebody else tried first the administrator is seen, too. It only goes this way, and it opens the device to
        // nobody: who approves it says for whom, and the command on the server approves it for that administrator alone.
        if (administrator && device.Status == DeviceStatus.Pending)
        {
            device.RequestedByUserId = user.Id;
        }

        if (administrator && !await db.RegisteredDevices.AnyAsync(d => d.Status == DeviceStatus.Approved, cancellationToken))
        {
            device.Status = DeviceStatus.Approved;
            device.Kind = request.IsDesktopApp ? Channels.DesktopApp : Channels.Computer;
            device.Name ??= FirstDeviceName;
            device.AllowAllUsers = true;
        }

        await db.SaveChangesAsync(cancellationToken);

        // Given again on every sign-in, so the cookie of a device in use never runs out.
        request.Assign(device.Id);
        if (status != device.Status || requester != device.RequestedByUserId)
        {
            // A new device waiting for approval (or the first one approved at once, or now an administrator's): the Cihazlar screen and the bell (issue 17).
            // After the cookie, so even a publisher that broke its never-throw promise cannot leave a saved device without
            // its cookie (review 17 engine M-4).
            live.Publish(new LiveSignal(LiveTopic.Devices, [], [], [], device.Id));
        }
        return device;
    }

    /// <summary>What the administrator called the device, for the log: read also when the caller has hung up, or nobody would see what they did.</summary>
    public Task<string?> NameOfAsync(Guid deviceId) =>
        db.RegisteredDevices.Where(d => d.Id == deviceId).Select(d => d.Name).SingleOrDefaultAsync(CancellationToken.None);
}
