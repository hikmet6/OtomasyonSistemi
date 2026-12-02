using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Authorization;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.Modules.Identity;

/// <summary>
/// Keeps the Manage permissions from turning into the administrator role. A caller who is not an
/// active member of the Yönetici role cannot add or remove that role, cannot touch a member of it or a
/// device open to one, cannot change the Yönetici role, and can hand out (through a role or personally)
/// only what they hold themselves, channel by channel. An administrator passes every check.
/// </summary>
internal sealed class EscalationGuard(
    IHttpContextAccessor http, UserManager<AppUser> users, PermissionEvaluator permissions, IdentityModuleDbContext db)
{
    public const string AdministratorsOnly = "Bu işlem için yönetici olmanız gerekir.";
    public const string NotHeld = "Sahip olmadığınız bir yetkiyi veremezsiniz.";
    public const string BranchNotHeld = "Sahip olmadığınız bir lokasyon erişimini veremezsiniz.";

    private static readonly Channels[] SingleChannels = [Channels.Phone, Channels.Computer, Channels.DesktopApp];

    private bool? _callerIsAdministrator;
    private Dictionary<Channels, HashSet<string>>? _held;

    public async Task<bool> CallerIsAdministratorAsync()
    {
        if (_callerIsAdministrator is null)
        {
            var id = http.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);
            var caller = id is null ? null : await users.FindByIdAsync(id);
            _callerIsAdministrator = caller is { IsActive: true } && await AdministratorGuard.IsAdministratorAsync(users, caller);
        }

        return _callerIsAdministrator.Value;
    }

    /// <summary>Refuses a non-administrator who acts on a member of the Yönetici role.</summary>
    public async Task<IResult?> ProtectAdministratorAsync(AppUser target) =>
        !await CallerIsAdministratorAsync() && await AdministratorGuard.IsAdministratorAsync(users, target)
            ? ApiProblems.Forbidden(AdministratorsOnly)
            : null;

    /// <summary>Refuses a non-administrator who changes the Yönetici role itself.</summary>
    public async Task<IResult?> ProtectAdministratorRoleAsync(AppRole role) =>
        role.Name == IdentitySetup.AdministratorRole && !await CallerIsAdministratorAsync()
            ? ApiProblems.Forbidden(AdministratorsOnly)
            : null;

    /// <summary>
    /// Refuses a non-administrator who adds or removes the Yönetici role, or adds a role holding a
    /// permission they do not hold on one of its channels. Roles kept or removed are not checked.
    /// </summary>
    public async Task<IResult?> CheckRoleChangeAsync(
        IReadOnlyCollection<string> current, IReadOnlyCollection<string> wanted, CancellationToken cancellationToken)
    {
        if (await CallerIsAdministratorAsync())
        {
            return null;
        }

        if (current.Contains(IdentitySetup.AdministratorRole) != wanted.Contains(IdentitySetup.AdministratorRole))
        {
            return ApiProblems.Forbidden(AdministratorsOnly);
        }

        var added = wanted.Except(current).ToList();
        var grants = await (
            from grant in db.RolePermissions
            join role in db.Roles on grant.RoleId equals role.Id
            where added.Contains(role.Name!)
            select new { grant.PermissionKey, grant.Channels }).ToListAsync(cancellationToken);

        return await CheckGrantsAsync(grants.Select(g => (g.PermissionKey, g.Channels)), cancellationToken);
    }

    /// <summary>Refuses a non-administrator who hands out a permission they do not hold on every one of the given channels.</summary>
    public async Task<IResult?> CheckGrantsAsync(IEnumerable<(string Key, Channels Channels)> grants, CancellationToken cancellationToken)
    {
        if (await CallerIsAdministratorAsync())
        {
            return null;
        }

        var held = await HeldAsync(cancellationToken);
        return grants.All(grant => Covers(held, grant.Key, grant.Channels)) ? null : ApiProblems.Forbidden(NotHeld);
    }

    /// <summary>Every role for an administrator; for anyone else, the roles they could assign, so never the Yönetici role.</summary>
    public async Task<List<RoleReference>> AssignableRolesAsync(CancellationToken cancellationToken)
    {
        var roles = await db.Roles.OrderBy(role => role.Name).Select(role => new RoleReference(role.Id, role.Name!)).ToListAsync(cancellationToken);
        if (await CallerIsAdministratorAsync())
        {
            return roles;
        }

        var held = await HeldAsync(cancellationToken);
        var grants = (await db.RolePermissions.Select(g => new { g.RoleId, g.PermissionKey, g.Channels }).ToListAsync(cancellationToken))
            .ToLookup(g => g.RoleId);
        return [.. roles.Where(role =>
            role.Name != IdentitySetup.AdministratorRole && grants[role.Id].All(g => Covers(held, g.PermissionKey, g.Channels)))];
    }

    /// <summary>
    /// Refuses a non-administrator who revokes a device open to all users or to an active member of the
    /// Yönetici role, or who changes such an approved device so that it no longer is. A device open to all
    /// users stays an administrator's call even while no active administrator exists.
    /// </summary>
    public async Task<IResult?> ProtectAdministratorDeviceAsync(
        RegisteredDevice device, bool revoking, bool allowAllUsers = false, IReadOnlyCollection<Guid>? allowedUserIds = null)
    {
        if (await CallerIsAdministratorAsync())
        {
            return null;
        }

        var administrators = (await users.GetUsersInRoleAsync(IdentitySetup.AdministratorRole)).Where(u => u.IsActive).Select(u => u.Id).ToList();
        var listedFor = administrators.Where(id => device.AllowedUsers.Any(u => u.UserId == id)).ToList();
        if (!device.AllowAllUsers && listedFor.Count == 0)
        {
            return null;
        }

        var stillOpen = !revoking && (device.Status != DeviceStatus.Approved
            || allowAllUsers
            || (!device.AllowAllUsers && listedFor.All(id => allowedUserIds?.Contains(id) == true)));
        return stillOpen ? null : ApiProblems.Forbidden(AdministratorsOnly);
    }

    /// <summary>
    /// Refuses a non-administrator who gives location access beyond their own: a location they have no
    /// access to, or Operate where they only View. Keeping, lowering and removing access stay free.
    /// </summary>
    public async Task<IResult?> CheckBranchAccessAsync(
        Dictionary<Guid, BranchAccessLevel> current, IReadOnlyList<UserBranchAccessEntry> wanted, CancellationToken cancellationToken)
    {
        if (await CallerIsAdministratorAsync())
        {
            return null;
        }

        var callerId = CallerId();
        var own = await db.BranchAccess.Where(a => a.UserId == callerId).ToDictionaryAsync(a => a.BranchId, a => a.Level, cancellationToken);
        var beyondOwn = wanted.Any(entry =>
            (!current.TryGetValue(entry.BranchId, out var before) || entry.Level > before)
            && (!own.TryGetValue(entry.BranchId, out var held) || entry.Level > held));
        return beyondOwn ? ApiProblems.Forbidden(BranchNotHeld) : null;
    }

    /// <summary>Refuses a non-administrator who changes the "Yalnızca işyeri ağından" flag on their own account.</summary>
    public async Task<IResult?> ProtectOwnWorkNetworkFlagAsync(AppUser target, bool? wanted) =>
        wanted is { } flag && flag != target.WorkNetworkOnly && target.Id == CallerId() && !await CallerIsAdministratorAsync()
            ? ApiProblems.Forbidden(AdministratorsOnly)
            : null;

    private Guid CallerId() =>
        Guid.TryParse(http.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : Guid.Empty;

    private static bool Covers(Dictionary<Channels, HashSet<string>> held, string key, Channels channels) =>
        SingleChannels.Where(channel => (channels & channel) != 0).All(channel => held[channel].Contains(key));

    /// <summary>The caller's effective permissions, one set per channel.</summary>
    private async Task<Dictionary<Channels, HashSet<string>>> HeldAsync(CancellationToken cancellationToken)
    {
        if (_held is null)
        {
            var id = CallerId();
            _held = [];
            foreach (var channel in SingleChannels)
            {
                _held[channel] = (await permissions.EffectiveAsync(id, channel, cancellationToken)).ToHashSet(StringComparer.Ordinal);
            }
        }

        return _held;
    }
}
