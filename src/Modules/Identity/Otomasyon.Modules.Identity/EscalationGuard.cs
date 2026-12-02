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
    /// Refuses a non-administrator who revokes a device open to a member of the Yönetici role, or who
    /// changes such an approved device so that it is no longer open to that member.
    /// </summary>
    public async Task<IResult?> ProtectAdministratorDeviceAsync(
        RegisteredDevice device, bool revoking, bool allowAllUsers = false, IReadOnlyCollection<Guid>? allowedUserIds = null)
    {
        if (await CallerIsAdministratorAsync())
        {
            return null;
        }

        var administrators = (await users.GetUsersInRoleAsync(IdentitySetup.AdministratorRole)).Select(u => u.Id).ToList();
        var openTo = administrators.Where(id => device.AllowAllUsers || device.AllowedUsers.Any(u => u.UserId == id)).ToList();
        if (openTo.Count == 0)
        {
            return null;
        }

        var stillOpen = !revoking && (device.Status != DeviceStatus.Approved
            || allowAllUsers
            || openTo.All(id => allowedUserIds?.Contains(id) == true));
        return stillOpen ? null : ApiProblems.Forbidden(AdministratorsOnly);
    }

    private static bool Covers(Dictionary<Channels, HashSet<string>> held, string key, Channels channels) =>
        SingleChannels.Where(channel => (channels & channel) != 0).All(channel => held[channel].Contains(key));

    /// <summary>The caller's effective permissions, one set per channel.</summary>
    private async Task<Dictionary<Channels, HashSet<string>>> HeldAsync(CancellationToken cancellationToken)
    {
        if (_held is null)
        {
            var id = Guid.TryParse(http.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsed) ? parsed : Guid.Empty;
            _held = [];
            foreach (var channel in SingleChannels)
            {
                _held[channel] = (await permissions.EffectiveAsync(id, channel, cancellationToken)).ToHashSet(StringComparer.Ordinal);
            }
        }

        return _held;
    }
}
