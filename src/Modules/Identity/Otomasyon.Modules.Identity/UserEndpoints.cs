using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Authorization;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.Modules.Identity;

internal static class UserEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var users = api.MapGroup("/users");
        users.MapGet("/", ListAsync).RequireAuthorization(PermissionPolicy.For(IdentityPermissions.UsersView));
        users.MapGet("/{id:guid}/effective-permissions", EffectivePermissionsAsync)
            .RequireAuthorization(PermissionPolicy.For(IdentityPermissions.UsersView));

        // Every change here can change what an open live connection may see (issue 17, K6).
        var manage = users.MapGroup("").RequireAuthorization(PermissionPolicy.For(IdentityPermissions.UsersManage))
            .PublishesLive(LiveTopic.Access);
        manage.MapGet("/assignable-roles", AssignableRolesAsync);
        manage.MapPost("/", CreateAsync);
        manage.MapPut("/{id:guid}", UpdateAsync);
        manage.MapPut("/{id:guid}/status", SetStatusAsync);
        manage.MapPost("/{id:guid}/password", ResetPasswordAsync);
        manage.MapPut("/{id:guid}/roles", SetRolesAsync);
        manage.MapPut("/{id:guid}/permissions", SetUserPermissionsAsync);
    }

    private static Task<IResult> SetUserPermissionsAsync(
        Guid id,
        SetUserPermissionsRequest request,
        UserManager<AppUser> users,
        IdentityModuleDbContext db,
        EscalationGuard guard,
        CancellationToken cancellationToken) =>
        EditUserAsync(id, users, db, cancellationToken, async user =>
        {
            if (await guard.ProtectAdministratorAsync(user) is { } refused)
            {
                return refused;
            }

            // Only what changed is written, so unchanged entries keep who set them and when.
            var stored = await db.UserPermissions.Where(p => p.UserId == id).ToDictionaryAsync(p => (p.PermissionKey, p.Effect), cancellationToken);
            if (AccessEdits.Differs(request.Opened, stored.Values.Select(p => new UserPermissionGrant(p.PermissionKey, p.Channels, p.Effect))))
            {
                return ApiProblems.Conflict("Kişisel izinler siz düzenlerken başka biri tarafından değiştirildi; yeniden okuyun.");
            }

            if (request.Permissions.Any(p => p.Effect == UserPermissionEffect.Deny) && await AdministratorGuard.IsAdministratorAsync(users, user))
            {
                return ApiProblems.Validation("permissions", "Yönetici rolündeki kullanıcıya kişisel Engelle verilemez.");
            }

            var problem = await PermissionRequests.ProblemWithUserGrantsAsync(request.Permissions, db, cancellationToken);
            if (problem is not null)
            {
                return ApiProblems.Validation("permissions", problem);
            }

            if (await guard.CheckGrantsAsync(Handed(stored, request.Permissions), cancellationToken) is { } notHeld)
            {
                return notHeld;
            }

            foreach (var wanted in request.Permissions)
            {
                if (stored.Remove((wanted.Key, wanted.Effect), out var entry))
                {
                    entry.Channels = wanted.Channels;
                }
                else
                {
                    db.UserPermissions.Add(new UserPermission { UserId = id, PermissionKey = wanted.Key, Effect = wanted.Effect, Channels = wanted.Channels });
                }
            }

            db.UserPermissions.RemoveRange(stored.Values);
            await db.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        });

    /// <summary>
    /// What a change of personal permissions hands out: new Grant channels, and Deny channels taken
    /// away, which give back whatever the roles grant there.
    /// </summary>
    private static IEnumerable<(string Key, Channels Channels)> Handed(
        Dictionary<(string Key, UserPermissionEffect Effect), UserPermission> stored, IReadOnlyList<UserPermissionGrant> wanted)
    {
        Channels ChannelsOf(IEnumerable<(string Key, Channels Channels, UserPermissionEffect Effect)> entries, string key, UserPermissionEffect effect) =>
            entries.Where(e => e.Key == key && e.Effect == effect).Aggregate(Channels.None, (all, e) => all | e.Channels);

        var before = stored.Values.Select(p => (p.PermissionKey, p.Channels, p.Effect)).ToList();
        var after = wanted.Select(p => (p.Key, p.Channels, p.Effect)).ToList();

        foreach (var grant in after.Where(p => p.Effect == UserPermissionEffect.Grant))
        {
            yield return (grant.Key, grant.Channels & ~ChannelsOf(before, grant.Key, UserPermissionEffect.Grant));
        }

        foreach (var deny in before.Where(p => p.Effect == UserPermissionEffect.Deny))
        {
            yield return (deny.PermissionKey, deny.Channels & ~ChannelsOf(after, deny.PermissionKey, UserPermissionEffect.Deny));
        }
    }

    private static Task<IResult> SetRolesAsync(
        Guid id,
        SetUserRolesRequest request,
        UserManager<AppUser> users,
        RoleManager<AppRole> roles,
        IdentityModuleDbContext db,
        EscalationGuard guard,
        CancellationToken cancellationToken) =>
        EditAdministratorsAsync(id, users, db, cancellationToken, async user =>
        {
            if (await guard.ProtectAdministratorAsync(user) is { } refused)
            {
                return refused;
            }

            if (AccessEdits.Differs(request.Opened, await db.UserRoles.Where(r => r.UserId == id).Select(r => r.RoleId).ToListAsync(cancellationToken)))
            {
                return ApiProblems.Conflict("Kullanıcının rolleri siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.");
            }

            var wanted = await RoleNamesAsync(roles, request.RoleIds);
            if (wanted is null)
            {
                return UnknownRole();
            }

            if (!wanted.Contains(IdentitySetup.AdministratorRole) && await AdministratorGuard.IsLastActiveAdministratorAsync(users, user))
            {
                return ApiProblems.Validation("roleIds", "Son aktif yöneticinin Yönetici rolü kaldırılamaz.");
            }

            var current = await users.GetRolesAsync(user);
            if (await guard.CheckRoleChangeAsync([.. current], wanted, cancellationToken) is { } notAllowed)
            {
                return notAllowed;
            }

            var removed = await users.RemoveFromRolesAsync(user, current.Except(wanted));
            if (!removed.Succeeded)
            {
                return ApiProblems.From(removed);
            }

            var added = await users.AddToRolesAsync(user, wanted.Except(current));
            return added.Succeeded ? Results.NoContent() : ApiProblems.From(added);
        });

    /// <summary>
    /// The roles the caller may assign, by id and name, so whoever manages users can pick roles without
    /// managing the roles themselves: every role for an administrator, otherwise those holding nothing the caller lacks.
    /// </summary>
    private static async Task<IResult> AssignableRolesAsync(EscalationGuard guard, CancellationToken cancellationToken) =>
        Results.Ok(await guard.AssignableRolesAsync(cancellationToken));

    private static async Task<IResult> ListAsync(UserManager<AppUser> users, IdentityModuleDbContext db, CancellationToken cancellationToken)
    {
        var ordered = await users.Users.OrderBy(user => user.UserName).ToListAsync(cancellationToken);
        return Results.Ok(await ToSummariesAsync(ordered, db, cancellationToken));
    }

    private static async Task<IResult> CreateAsync(
        CreateUserRequest request,
        UserManager<AppUser> users,
        RoleManager<AppRole> roles,
        IdentityModuleDbContext db,
        EscalationGuard guard,
        CancellationToken cancellationToken)
    {
        var roleNames = await RoleNamesAsync(roles, request.RoleIds ?? []);
        if (roleNames is null)
        {
            return UnknownRole();
        }

        if (await guard.CheckRoleChangeAsync([], roleNames, cancellationToken) is { } notAllowed)
        {
            return notAllowed;
        }

        var user = new AppUser
        {
            UserName = request.UserName,
            FullName = request.FullName,
            Email = request.Email,
            PhoneNumber = request.PhoneNumber,
            WorkNetworkOnly = request.WorkNetworkOnly,
        };

        // The user and its roles are two saves: when the second fails, no user without roles may stay and hold the name.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var result = await users.CreateAsync(user, request.Password);
        if (result.Succeeded && roleNames.Count > 0)
        {
            result = await users.AddToRolesAsync(user, roleNames);
        }

        if (!result.Succeeded)
        {
            return ApiProblems.From(result);
        }

        await transaction.CommitAsync(cancellationToken);
        return Results.Created($"/api/users/{user.Id}", (await ToSummariesAsync([user], db, cancellationToken))[0]);
    }

    private static async Task<IResult> EffectivePermissionsAsync(
        Guid id, Channels channel, UserManager<AppUser> users, PermissionEvaluator permissions, CancellationToken cancellationToken)
    {
        // A combined value (e.g. All) would mix channels and mark something granted that holds on only one.
        if (channel is not (Channels.Phone or Channels.Computer or Channels.DesktopApp))
        {
            return ApiProblems.Validation("channel", "Tek bir kanal seçilmeli: Phone, Computer ya da DesktopApp.");
        }

        return await users.FindByIdAsync(id.ToString()) is null
            ? Results.NotFound()
            : Results.Ok(await permissions.ExplainAsync(id, channel, cancellationToken));
    }

    /// <summary>The names of the given roles, or null when any of them does not exist.</summary>
    private static async Task<List<string>?> RoleNamesAsync(RoleManager<AppRole> roles, IReadOnlyCollection<Guid> roleIds)
    {
        var names = await roles.Roles.Where(role => roleIds.Contains(role.Id)).Select(role => role.Name!).ToListAsync();
        return names.Count == roleIds.Distinct().Count() ? names : null;
    }

    private static IResult UnknownRole() => ApiProblems.Validation("roleIds", "Böyle bir rol yok.");

    private static Task<IResult> UpdateAsync(
        Guid id, UpdateUserRequest request, UserManager<AppUser> users, IdentityModuleDbContext db, EscalationGuard guard, CancellationToken cancellationToken)
    {
        // Only the restriction asks who else is an administrator.
        return request.WorkNetworkOnly is true
            ? EditAdministratorsAsync(id, users, db, cancellationToken, EditAsync)
            : EditUserAsync(id, users, db, cancellationToken, EditAsync);

        async Task<IResult> EditAsync(AppUser user)
        {
            if (await guard.ProtectAdministratorAsync(user) is { } refused)
            {
                return refused;
            }

            if (request.Opened is { } opened && opened != new UserCard(user.FullName, user.Email, user.PhoneNumber, user.WorkNetworkOnly))
            {
                return ApiProblems.Conflict("Kullanıcı kartı siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.");
            }

            // A flagged user could otherwise lift their own restriction, or a user manager impose one on themselves by mistake.
            if (await guard.ProtectOwnWorkNetworkFlagAsync(user, request.WorkNetworkOnly) is { } ownFlag)
            {
                return ownFlag;
            }

            if (request.WorkNetworkOnly is true && !user.WorkNetworkOnly && await AdministratorGuard.IsLastActiveAdministratorAsync(users, user))
            {
                return ApiProblems.Validation("workNetworkOnly", "Son aktif yönetici yalnızca işyeri ağına kısıtlanamaz.");
            }

            user.FullName = request.FullName;
            user.Email = request.Email;
            user.PhoneNumber = request.PhoneNumber;
            user.WorkNetworkOnly = request.WorkNetworkOnly ?? user.WorkNetworkOnly;

            var result = await users.UpdateAsync(user);
            return result.Succeeded ? Results.Ok((await ToSummariesAsync([user], db, cancellationToken))[0]) : ApiProblems.From(result);
        }
    }

    private static Task<IResult> SetStatusAsync(
        Guid id, SetUserStatusRequest request, UserManager<AppUser> users, IdentityModuleDbContext db, EscalationGuard guard, CancellationToken cancellationToken) =>
        EditAdministratorsAsync(id, users, db, cancellationToken, async user =>
        {
            if (await guard.ProtectAdministratorAsync(user) is { } refused)
            {
                return refused;
            }

            if (!request.IsActive && await AdministratorGuard.IsLastActiveAdministratorAsync(users, user))
            {
                return ApiProblems.Validation("isActive", "Son aktif yönetici pasife alınamaz.");
            }

            user.IsActive = request.IsActive;

            // A new security stamp makes every open session of this user fail its next validation.
            var result = await users.UpdateSecurityStampAsync(user);
            return result.Succeeded ? Results.Ok((await ToSummariesAsync([user], db, cancellationToken))[0]) : ApiProblems.From(result);
        });

    private static Task<IResult> ResetPasswordAsync(
        Guid id,
        ResetPasswordRequest request,
        UserManager<AppUser> users,
        EscalationGuard guard,
        DeviceAttempts attempts,
        StrangerAttempts strangers,
        IdentityModuleDbContext db,
        CancellationToken cancellationToken) =>
        EditUserAsync(id, users, db, cancellationToken, async user =>
        {
            if (await guard.ProtectAdministratorAsync(user) is { } refused)
            {
                return refused;
            }

            var result = await PasswordReset.RunAsync(users, attempts, user, request.NewPassword, cancellationToken);
            if (!result.Succeeded)
            {
                return ApiProblems.From(result);
            }

            strangers.Forget(user.NormalizedUserName!);
            return Results.NoContent();
        });

    /// <summary>As <see cref="WithUserAsync"/>, with the user's row held: two edits of one user follow each other (<see cref="AccessEdits"/>).</summary>
    private static Task<IResult> EditUserAsync(
        Guid id, UserManager<AppUser> users, IdentityModuleDbContext db, CancellationToken cancellationToken, Func<AppUser, Task<IResult>> edit) =>
        db.OfUserAsync(id, () => WithUserAsync(id, users, edit), cancellationToken);

    /// <summary>As <see cref="EditUserAsync"/>, for an edit that asks for the last active administrator (<see cref="AccessEdits.OfAdministratorsAsync"/>).</summary>
    private static Task<IResult> EditAdministratorsAsync(
        Guid id, UserManager<AppUser> users, IdentityModuleDbContext db, CancellationToken cancellationToken, Func<AppUser, Task<IResult>> edit) =>
        db.OfAdministratorsAsync(id, () => WithUserAsync(id, users, edit), cancellationToken);

    private static async Task<IResult> WithUserAsync(Guid id, UserManager<AppUser> users, Func<AppUser, Task<IResult>> action)
    {
        var user = await users.FindByIdAsync(id.ToString());
        return user is null ? Results.NotFound() : await action(user);
    }

    private static async Task<List<UserSummary>> ToSummariesAsync(
        IReadOnlyCollection<AppUser> users, IdentityModuleDbContext db, CancellationToken cancellationToken)
    {
        var ids = users.Select(user => user.Id).ToList();
        var memberships = await (
            from membership in db.UserRoles
            join role in db.Roles on membership.RoleId equals role.Id
            where ids.Contains(membership.UserId)
            orderby role.Name
            select new { membership.UserId, Role = new RoleReference(role.Id, role.Name!) }).ToListAsync(cancellationToken);

        return [.. users.Select(user => new UserSummary(
            user.Id, user.UserName!, user.FullName, user.Email, user.PhoneNumber, user.IsActive,
            user.CreatedAt, user.CreatedBy, user.UpdatedAt, user.UpdatedBy,
            [.. memberships.Where(m => m.UserId == user.Id).Select(m => m.Role)],
            user.WorkNetworkOnly))];
    }
}
