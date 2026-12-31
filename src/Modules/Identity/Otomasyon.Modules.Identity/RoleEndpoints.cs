using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.Modules.Identity;

internal static class RoleEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var roles = api.MapGroup("/roles").RequireAuthorization(PermissionPolicy.For(IdentityPermissions.RolesManage))
            .PublishesLive(LiveTopic.Access);

        roles.MapGet("/", ListAsync);
        roles.MapPost("/", CreateAsync);
        roles.MapPut("/{id:guid}/permissions", SetPermissionsAsync);
    }

    private static async Task<IResult> ListAsync(IdentityModuleDbContext db, CancellationToken cancellationToken)
    {
        var roles = await db.Roles.OrderBy(role => role.Name).ToListAsync(cancellationToken);
        var grants = await db.RolePermissions.ToListAsync(cancellationToken);

        return Results.Ok(roles.Select(role => new RoleSummary(
            role.Id,
            role.Name!,
            [.. grants.Where(g => g.RoleId == role.Id).OrderBy(g => g.PermissionKey).Select(g => new PermissionGrant(g.PermissionKey, g.Channels))])));
    }

    private static async Task<IResult> CreateAsync(CreateRoleRequest request, RoleManager<AppRole> roles)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return ApiProblems.Validation("name", "Rol adı gerekli.");
        }

        var role = new AppRole(request.Name.Trim());
        var result = await roles.CreateAsync(role);
        return result.Succeeded
            ? Results.Created($"/api/roles/{role.Id}", new RoleSummary(role.Id, role.Name!, []))
            : ApiProblems.From(result);
    }

    private static Task<IResult> SetPermissionsAsync(
        Guid id, SetRolePermissionsRequest request, IdentityModuleDbContext db, EscalationGuard guard, CancellationToken cancellationToken) =>
        db.OfRoleAsync(id, () => SetHeldPermissionsAsync(id, request, db, guard, cancellationToken), cancellationToken);

    private static async Task<IResult> SetHeldPermissionsAsync(
        Guid id, SetRolePermissionsRequest request, IdentityModuleDbContext db, EscalationGuard guard, CancellationToken cancellationToken)
    {
        var role = await db.Roles.FindAsync([id], cancellationToken);
        if (role is null)
        {
            return Results.NotFound();
        }

        if (await guard.ProtectAdministratorRoleAsync(role) is { } refused)
        {
            return refused;
        }

        if (role.Name == IdentitySetup.AdministratorRole)
        {
            return ApiProblems.Validation("roleId", "Yönetici rolü her zaman tüm izinlere sahiptir; izinleri değiştirilemez.");
        }

        // Only what changed is written, so unchanged grants keep who granted them and when.
        var stored = await db.RolePermissions.Where(g => g.RoleId == id).ToDictionaryAsync(g => g.PermissionKey, StringComparer.Ordinal, cancellationToken);
        if (AccessEdits.Differs(request.Opened, stored.Values.Select(g => new PermissionGrant(g.PermissionKey, g.Channels))))
        {
            return ApiProblems.Conflict("Rolün izinleri siz düzenlerken başka biri tarafından değiştirildi; yeniden okuyun.");
        }

        var problem = await PermissionRequests.ProblemWithRoleGrantsAsync(request.Permissions, db, cancellationToken);
        if (problem is not null)
        {
            return ApiProblems.Validation("permissions", problem);
        }

        // Only what the request adds (a new key or a new channel) is checked against what the caller holds.
        var added = request.Permissions.Select(wanted =>
            (wanted.Key, wanted.Channels & ~(stored.TryGetValue(wanted.Key, out var grant) ? grant.Channels : Channels.None)));
        if (await guard.CheckGrantsAsync(added, cancellationToken) is { } notHeld)
        {
            return notHeld;
        }

        foreach (var wanted in request.Permissions)
        {
            if (stored.Remove(wanted.Key, out var grant))
            {
                grant.Channels = wanted.Channels;
            }
            else
            {
                db.RolePermissions.Add(new RolePermission { RoleId = id, PermissionKey = wanted.Key, Channels = wanted.Channels });
            }
        }

        db.RolePermissions.RemoveRange(stored.Values);
        await db.SaveChangesAsync(cancellationToken);
        return Results.NoContent();
    }
}
