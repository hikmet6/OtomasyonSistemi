using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.Modules.Identity;

/// <summary>Startup work: migrations, the permission catalog, the starting roles and the first administrator.</summary>
internal static class IdentitySetup
{
    /// <summary>Holds every catalog permission on every channel; kept that way at each startup.</summary>
    public const string AdministratorRole = "Yönetici";

    private static readonly string[] OtherStartingRoles = ["Şube Sorumlusu", "Satış Personeli", "Depo Personeli"];

    private static readonly Regex KeyFormat = new(@"^[A-Z][A-Za-z]*\.[A-Z][A-Za-z]*\.[A-Z][A-Za-z]*$", RegexOptions.CultureInvariant);

    public static async Task RunAsync(IServiceProvider provider, CancellationToken cancellationToken)
    {
        var db = provider.GetRequiredService<IdentityModuleDbContext>();
        await db.Database.MigrateAsync(cancellationToken);

        await SyncCatalogAsync(db, provider.GetServices<PermissionDefinition>(), cancellationToken);
        await EnsureStartingRolesAsync(provider.GetRequiredService<RoleManager<AppRole>>(), db, cancellationToken);
        await EnsureFirstAdministratorAsync(provider, cancellationToken);
    }

    private static async Task SyncCatalogAsync(
        IdentityModuleDbContext db, IEnumerable<PermissionDefinition> definitions, CancellationToken cancellationToken)
    {
        var wanted = definitions.ToList();
        var duplicate = wanted.GroupBy(d => d.Key, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new InvalidOperationException($"Permission '{duplicate.Key}' is defined more than once.");
        }

        var malformed = wanted.FirstOrDefault(d => !KeyFormat.IsMatch(d.Key));
        if (malformed is not null)
        {
            throw new InvalidOperationException($"Permission '{malformed.Key}' does not follow Module.Feature.Action (ADR 0004).");
        }

        var stored = await db.Permissions.ToDictionaryAsync(p => p.Key, StringComparer.Ordinal, cancellationToken);
        foreach (var definition in wanted)
        {
            if (!stored.Remove(definition.Key, out var permission))
            {
                permission = new Permission { Key = definition.Key };
                db.Permissions.Add(permission);
            }

            permission.Module = definition.Module;
            permission.Feature = definition.Feature;
            permission.Action = definition.Action;
            permission.Description = definition.Description;
        }

        // Keys the code no longer checks leave the catalog; their grants go with them (cascade).
        db.Permissions.RemoveRange(stored.Values);
        await db.SaveChangesAsync(cancellationToken);
    }

    private static async Task EnsureStartingRolesAsync(
        RoleManager<AppRole> roles, IdentityModuleDbContext db, CancellationToken cancellationToken)
    {
        var administrator = await FindOrCreateRoleAsync(roles, AdministratorRole);
        var catalog = await db.Permissions.Select(p => p.Key).ToListAsync(cancellationToken);
        var held = await db.RolePermissions.Where(g => g.RoleId == administrator.Role.Id).ToListAsync(cancellationToken);
        foreach (var key in catalog)
        {
            var grant = held.FirstOrDefault(g => g.PermissionKey == key);
            if (grant is null)
            {
                db.RolePermissions.Add(new RolePermission { RoleId = administrator.Role.Id, PermissionKey = key, Channels = Channels.All });
            }
            else
            {
                grant.Channels = Channels.All;
            }
        }

        foreach (var name in OtherStartingRoles)
        {
            var (role, created) = await FindOrCreateRoleAsync(roles, name);
            if (created)
            {
                db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionKey = IdentityPermissions.Login, Channels = Channels.All });
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static async Task<(AppRole Role, bool Created)> FindOrCreateRoleAsync(RoleManager<AppRole> roles, string name)
    {
        var existing = await roles.FindByNameAsync(name);
        if (existing is not null)
        {
            return (existing, false);
        }

        var role = new AppRole(name);
        EnsureSucceeded(await roles.CreateAsync(role), $"create the role '{name}'");
        return (role, true);
    }

    private static async Task EnsureFirstAdministratorAsync(IServiceProvider provider, CancellationToken cancellationToken)
    {
        var users = provider.GetRequiredService<UserManager<AppUser>>();
        if (await users.Users.AnyAsync(cancellationToken))
        {
            return;
        }

        var bootstrap = provider.GetRequiredService<IOptions<BootstrapAdminOptions>>().Value;
        if (string.IsNullOrWhiteSpace(bootstrap.UserName) || string.IsNullOrWhiteSpace(bootstrap.Password))
        {
            var logger = provider.GetRequiredService<ILogger<BootstrapAdminOptions>>();
            logger.LogWarning("No users exist and Bootstrap:Admin is not configured; nobody can sign in yet.");
            return;
        }

        var admin = new AppUser { UserName = bootstrap.UserName, FullName = bootstrap.FullName ?? bootstrap.UserName };
        EnsureSucceeded(await users.CreateAsync(admin, bootstrap.Password), "create the first administrator");
        EnsureSucceeded(await users.AddToRoleAsync(admin, AdministratorRole), "give the first administrator its role");
    }

    private static void EnsureSucceeded(IdentityResult result, string action)
    {
        if (!result.Succeeded)
        {
            var errors = string.Join("; ", result.Errors.Select(error => error.Description));
            throw new InvalidOperationException($"Could not {action}: {errors}");
        }
    }
}

internal sealed class BootstrapAdminOptions
{
    public const string Section = "Bootstrap:Admin";

    public string? UserName { get; set; }

    public string? Password { get; set; }

    public string? FullName { get; set; }
}
