using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.Modules.Identity.Devices;

/// <summary>
/// The production channel (ADR 0004): the kind of the approved device the request's device cookie
/// names, if that device is open to the user. Everything else, a missing, forged, unknown, pending or
/// revoked device, or a user the device is not open to, is <see cref="Channels.None"/>, which holds no
/// permission. The user agent is never consulted. Read fresh on every request, so a revoked device's
/// session fails its next request.
/// </summary>
internal sealed class DeviceRequestChannel(DeviceCookie cookie, IdentityModuleDbContext db) : IRequestChannel
{
    private readonly Dictionary<(Guid DeviceId, Guid UserId), Channels> _known = [];

    public async Task<Channels> ForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        if (cookie.DeviceId is not { } deviceId)
        {
            return Channels.None;
        }

        if (_known.TryGetValue((deviceId, userId), out var known))
        {
            return known;
        }

        var device = await db.RegisteredDevices
            .AsNoTracking()
            .Where(d => d.Id == deviceId)
            .Select(d => new { d.Status, d.Kind, d.AllowAllUsers, Listed = d.AllowedUsers.Any(u => u.UserId == userId) })
            .SingleOrDefaultAsync(cancellationToken);

        var channel = device is null ? Channels.None : ChannelOf(device.Status, device.Kind, device.AllowAllUsers, device.Listed);

        // None is asked again: signing in on the first device approves it within the request.
        if (channel != Channels.None)
        {
            _known[(deviceId, userId)] = channel;
        }

        return channel;
    }

    /// <summary>The rule: an approved phone or computer, open to everyone or listing the user, is its kind; anything else is None.</summary>
    public static Channels ChannelOf(DeviceStatus status, Channels kind, bool allowAllUsers, bool listed) =>
        status == DeviceStatus.Approved && kind is Channels.Phone or Channels.Computer && (allowAllUsers || listed) ? kind : Channels.None;
}
