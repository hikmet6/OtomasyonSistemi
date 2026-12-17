using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Otomasyon.Modules.Identity.Authorization;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Devices;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.Modules.Identity;

/// <summary>
/// The live hub's view of a connection (issue 17, K6). The identity comes from the connecting request: the session's user
/// and security stamp, and the device cookie. Reading it again, outside any request, applies the session's own rules: an
/// inactive user or a changed stamp (password reset, deactivation) is signed out; the device must be approved and open to
/// the user (the rule of <see cref="DeviceRequestChannel"/>); the permissions are those of the device's channel and the
/// login permission must be among them; the locations are those the user may see (all for the administrator).
/// </summary>
internal sealed class LiveAccessReader(
    IHttpContextAccessor accessor,
    DeviceCookie cookie,
    IOptions<IdentityOptions> identityOptions,
    IdentityModuleDbContext db,
    PermissionEvaluator permissions,
    IBranchAccess branches) : ILiveAccess
{
    public Task<LiveIdentity?> IdentifyAsync(CancellationToken cancellationToken = default)
    {
        var user = accessor.HttpContext?.User;
        var stamp = user?.FindFirstValue(identityOptions.Value.ClaimsIdentity.SecurityStampClaimType);
        return Task.FromResult(
            Guid.TryParse(user?.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) && !string.IsNullOrEmpty(stamp) && cookie.DeviceId is { } deviceId
                ? new LiveIdentity(userId, deviceId, stamp)
                : null);
    }

    public async Task<LiveAccess> ReadAsync(LiveIdentity identity, CancellationToken cancellationToken = default)
    {
        var user = await db.Users
            .AsNoTracking()
            .Where(u => u.Id == identity.UserId)
            .Select(u => new { u.IsActive, u.SecurityStamp })
            .SingleOrDefaultAsync(cancellationToken);
        if (user is not { IsActive: true } || !string.Equals(user.SecurityStamp, identity.SecurityStamp, StringComparison.Ordinal))
        {
            return LiveAccess.SignedOut;
        }

        var device = await db.RegisteredDevices
            .AsNoTracking()
            .Where(d => d.Id == identity.DeviceId)
            .Select(d => new { d.Status, d.Kind, d.AllowAllUsers, Listed = d.AllowedUsers.Any(u => u.UserId == identity.UserId) })
            .SingleOrDefaultAsync(cancellationToken);
        var channel = device is null ? Channels.None : DeviceRequestChannel.ChannelOf(device.Status, device.Kind, device.AllowAllUsers, device.Listed);
        if (channel == Channels.None)
        {
            return LiveAccess.SignedOut;
        }

        var keys = (await permissions.EffectiveAsync(identity.UserId, channel, cancellationToken)).ToHashSet(StringComparer.Ordinal);
        if (!keys.Contains(IdentityPermissions.Login))
        {
            return LiveAccess.SignedOut;
        }

        var visible = (await branches.ListAsync(identity.UserId, cancellationToken)).Select(b => b.BranchId).ToHashSet();
        return new LiveAccess(true, keys, visible);
    }
}
