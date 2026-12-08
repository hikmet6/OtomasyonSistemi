using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.Modules.Identity.Authorization;

/// <summary>
/// Effective permissions of a user on a channel (ADR 0004): everything the user's roles grant,
/// plus the user's own grants, minus the user's own denies. A deny always wins.
/// Scoped: a request reads a user's grants once per channel however many permissions it checks (review 08 platform
/// M2), and again after it saves a change of its own (a role or a grant edited in the same request).
/// </summary>
internal sealed class PermissionEvaluator
{
    private readonly IdentityModuleDbContext db;
    private readonly Dictionary<(Guid UserId, Channels Channel), GrantSources> read = [];

    public PermissionEvaluator(IdentityModuleDbContext db)
    {
        this.db = db;
        db.SavedChanges += (_, _) => read.Clear();
    }

    /// <summary>Every catalog permission for the user on the channel, granted or not, with its sources.</summary>
    public async Task<IReadOnlyList<EffectivePermission>> ExplainAsync(Guid userId, Channels channel, CancellationToken cancellationToken = default)
    {
        var sources = await LoadAsync(userId, channel, cancellationToken);
        var catalog = await db.Permissions.Select(p => p.Key).ToListAsync(cancellationToken);
        return [.. catalog.Order(StringComparer.Ordinal).Select(sources.Decide)];
    }

    /// <summary>The keys the user holds on the channel, in ordinal order.</summary>
    public async Task<IReadOnlyList<string>> EffectiveAsync(Guid userId, Channels channel, CancellationToken cancellationToken = default)
    {
        var sources = await LoadAsync(userId, channel, cancellationToken);
        return [.. sources.Keys.Order(StringComparer.Ordinal).Select(sources.Decide).Where(p => p.Granted).Select(p => p.Key)];
    }

    public async Task<bool> HasAsync(Guid userId, string permissionKey, Channels channel, CancellationToken cancellationToken = default) =>
        (await LoadAsync(userId, channel, cancellationToken)).Decide(permissionKey).Granted;

    private async Task<GrantSources> LoadAsync(Guid userId, Channels channel, CancellationToken cancellationToken)
    {
        if (read.TryGetValue((userId, channel), out var known))
        {
            return known;
        }

        var sources = await ReadAsync(userId, channel, cancellationToken);
        read[(userId, channel)] = sources;
        return sources;
    }

    private async Task<GrantSources> ReadAsync(Guid userId, Channels channel, CancellationToken cancellationToken)
    {
        var fromRoles = await (
            from membership in db.UserRoles
            join grant in db.RolePermissions on membership.RoleId equals grant.RoleId
            join role in db.Roles on membership.RoleId equals role.Id
            where membership.UserId == userId && (grant.Channels & channel) != 0
            select new { grant.PermissionKey, RoleName = role.Name! }).ToListAsync(cancellationToken);

        var own = await db.UserPermissions
            .Where(grant => grant.UserId == userId && (grant.Channels & channel) != 0)
            .Select(grant => new { grant.PermissionKey, grant.Effect })
            .ToListAsync(cancellationToken);

        return new GrantSources(
            fromRoles.ToLookup(g => g.PermissionKey, g => g.RoleName, StringComparer.Ordinal),
            own.GroupBy(g => g.PermissionKey, StringComparer.Ordinal).ToDictionary(
                g => g.Key,
                g => g.Any(x => x.Effect == UserPermissionEffect.Deny) ? UserPermissionEffect.Deny : UserPermissionEffect.Grant,
                StringComparer.Ordinal));
    }

    /// <summary>What applies to one user on one channel; <see cref="Decide"/> holds the rule.</summary>
    private sealed record GrantSources(ILookup<string, string> RolesByKey, Dictionary<string, UserPermissionEffect> Own)
    {
        public IEnumerable<string> Keys => RolesByKey.Select(g => g.Key).Union(Own.Keys, StringComparer.Ordinal);

        public EffectivePermission Decide(string key)
        {
            List<PermissionSource> sources =
                [.. RolesByKey[key].Order(StringComparer.Ordinal).Select(name => new PermissionSource(PermissionSourceKind.Role, name))];

            var hasOwn = Own.TryGetValue(key, out var effect);
            if (hasOwn)
            {
                sources.Add(new PermissionSource(
                    effect == UserPermissionEffect.Deny ? PermissionSourceKind.UserDeny : PermissionSourceKind.UserGrant));
            }

            var granted = hasOwn ? effect == UserPermissionEffect.Grant : sources.Count > 0;
            return new EffectivePermission(key, granted, sources);
        }
    }
}
