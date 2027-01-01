using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Authorization;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Modules.Identity.Persistence;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Identity.Devices;

internal static class DeviceEndpoints
{
    private const int NameLength = 100;

    public static void Map(IEndpointRouteBuilder api)
    {
        var devices = api.MapGroup("/devices");
        devices.MapGet("/", ListAsync).RequireAuthorization(PermissionPolicy.For(IdentityPermissions.DevicesView));
        devices.MapGet("/current", CurrentAsync).RequireAuthorization();

        var manage = devices.MapGroup("").RequireAuthorization(PermissionPolicy.For(IdentityPermissions.DevicesManage));
        manage.MapGet("/assignable-users", AssignableUsersAsync);
        manage.MapPost("/{id:guid}/approve", ApproveAsync).PublishesLive(LiveTopic.Devices, LiveTopic.Access);
        manage.MapPost("/{id:guid}/revoke", RevokeAsync).PublishesLive(LiveTopic.Devices, LiveTopic.Access);
    }

    /// <summary>
    /// The device this request comes from, if it is approved and open to the caller (any signed-in user may ask; a device
    /// the caller may not use, a pending or revoked one, or no genuine device: every field null).
    /// </summary>
    private static async Task<IResult> CurrentAsync(RequestDevice current, ClaimsPrincipal user, IdentityModuleDbContext db, CancellationToken cancellationToken)
    {
        var none = new CurrentDeviceResponse(null, null, Channels.None, null);
        if (current.Id is not { } deviceId || !Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return Results.Ok(none);
        }

        var device = await db.RegisteredDevices
            .AsNoTracking()
            .Where(d => d.Id == deviceId && d.Status == DeviceStatus.Approved && (d.AllowAllUsers || d.AllowedUsers.Any(u => u.UserId == userId)))
            .Select(d => new CurrentDeviceResponse(d.Id, d.Name, d.Kind, d.BranchId))
            .SingleOrDefaultAsync(cancellationToken);
        return Results.Ok(device ?? none);
    }

    /// <summary>Active users by id and names, so whoever manages devices can limit one to some users without seeing the user list.</summary>
    private static async Task<IResult> AssignableUsersAsync(IdentityModuleDbContext db, CancellationToken cancellationToken) =>
        Results.Ok(await db.Users
            .Where(u => u.IsActive)
            .OrderBy(u => u.FullName).ThenBy(u => u.UserName)
            .Select(u => new UserReference(u.Id, u.UserName!, u.FullName))
            .ToListAsync(cancellationToken));

    /// <summary>Pending devices first (newest on top), then approved, then revoked ones.</summary>
    private static async Task<IResult> ListAsync(IdentityModuleDbContext db, CancellationToken cancellationToken)
    {
        var devices = await db.RegisteredDevices
            .AsNoTracking()
            .Include(d => d.AllowedUsers)
            .OrderBy(d => d.Status).ThenBy(d => d.Name).ThenByDescending(d => d.CreatedAt)
            .ToListAsync(cancellationToken);

        var userIds = devices.SelectMany(d => d.AllowedUsers.Select(u => u.UserId))
            .Concat(devices.Where(d => d.RequestedByUserId is not null).Select(d => d.RequestedByUserId!.Value))
            .Distinct()
            .ToList();
        var people = await db.Users
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new UserReference(u.Id, u.UserName!, u.FullName))
            .ToDictionaryAsync(u => u.Id, cancellationToken);

        return Results.Ok(devices.Select(d => new RegisteredDeviceSummary(
            d.Id,
            d.Name,
            d.Kind,
            d.BranchId,
            d.Status,
            d.AllowAllUsers,
            [.. d.AllowedUsers.Select(u => people[u.UserId]).OrderBy(u => u.UserName, StringComparer.Ordinal)],
            d.RequestedByUserId is { } requester ? people[requester] : null,
            d.UserAgent,
            d.CreatedAt,
            d.LastSeenAt,
            d.UpdatedAt)));
    }

    /// <summary>Approves a pending or revoked device, or changes an approved one.</summary>
    private static Task<IResult> ApproveAsync(
        Guid id,
        ApproveDeviceRequest request,
        ClaimsPrincipal principal,
        RequestDevice current,
        IdentityModuleDbContext db,
        IBranchDirectory branches,
        EscalationGuard guard,
        PermissionEvaluator permissions,
        CancellationToken cancellationToken) =>
        db.OfDeviceAsync(id, () => ApproveHeldAsync(id, request, principal, current, db, branches, guard, permissions, cancellationToken), cancellationToken);

    private static async Task<IResult> ApproveHeldAsync(
        Guid id,
        ApproveDeviceRequest request,
        ClaimsPrincipal principal,
        RequestDevice current,
        IdentityModuleDbContext db,
        IBranchDirectory branches,
        EscalationGuard guard,
        PermissionEvaluator permissions,
        CancellationToken cancellationToken)
    {
        var device = await db.RegisteredDevices.Include(d => d.AllowedUsers).SingleOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (device is null)
        {
            return Results.NotFound();
        }

        if (await guard.ProtectAdministratorDeviceAsync(device, revoking: false, request.AllowAllUsers, request.AllowedUserIds ?? []) is { } refused)
        {
            return refused;
        }

        if (request.Opened is { } opened && IsStale(opened, device))
        {
            return ApiProblems.Conflict("Cihaz siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.");
        }

        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            return ApiProblems.Validation("name", "Cihaz adı gerekli.");
        }

        if (name.Length > NameLength)
        {
            return ApiProblems.Validation("name", $"Cihaz adı en fazla {NameLength} karakter olabilir.");
        }

        // What the app's device may be was settled when it was registered: otherwise a browser could be given the app's permissions, or the app a browser's.
        if (device.Kind == Channels.DesktopApp)
        {
            if (request.Kind != Channels.DesktopApp)
            {
                return ApiProblems.Validation("kind", "Bu cihaz masaüstü uygulaması; türü değiştirilemez.");
            }
        }
        else if (request.Kind is not (Channels.Phone or Channels.Computer))
        {
            return ApiProblems.Validation("kind", "Cihaz türü Telefon ya da Bilgisayar olmalı.");
        }

        // The kind is the channel: where the login permission does not reach the other one, the session in hand would end with the save.
        if (current.Id == id && request.Kind != device.Kind && CurrentUserId(principal) is { } caller
            && !await guard.CallerIsAdministratorAsync()
            && !await permissions.HasAsync(caller, IdentityPermissions.Login, request.Kind, cancellationToken))
        {
            return ApiProblems.Validation("kind", KindInHandMessage(request.Kind));
        }

        if (request.BranchId is { } branchId && !await branches.ExistsAsync(branchId, cancellationToken))
        {
            return ApiProblems.Validation("branchId", "Böyle bir lokasyon yok.");
        }

        List<Guid> allowed = request.AllowAllUsers ? [] : [.. (request.AllowedUserIds ?? []).Distinct()];
        if (!request.AllowAllUsers)
        {
            if (allowed.Count == 0)
            {
                return ApiProblems.Validation("allowedUserIds", "Cihazı kullanacak en az bir kullanıcı seçilmeli ya da cihaz tüm kullanıcılara açılmalı.");
            }

            if (await db.Users.CountAsync(u => allowed.Contains(u.Id), cancellationToken) != allowed.Count)
            {
                return ApiProblems.Validation("allowedUserIds", "Böyle bir kullanıcı yok.");
            }

            // Limiting the device in hand to others would lock its administrator out mid-session.
            if (current.Id == id && CurrentUserId(principal) is { } self && !allowed.Contains(self))
            {
                return ApiProblems.Validation("allowedUserIds", "Kullandığınız cihazda kendinizi izinli kullanıcılardan çıkaramazsınız.");
            }
        }

        device.Status = DeviceStatus.Approved;
        device.Name = name;
        device.Kind = request.Kind;
        device.BranchId = request.BranchId;
        device.AllowAllUsers = request.AllowAllUsers;

        // Only what changed is written, so unchanged entries keep who added them and when.
        device.AllowedUsers.RemoveAll(u => !allowed.Contains(u.UserId));
        device.AllowedUsers.AddRange(allowed
            .Where(userId => device.AllowedUsers.All(u => u.UserId != userId))
            .Select(userId => new RegisteredDeviceUser { DeviceId = id, UserId = userId }));

        await db.SaveChangesAsync(cancellationToken);
        return Results.NoContent();
    }

    private static bool IsStale(DeviceSettings opened, RegisteredDevice device) =>
        (opened.Status, opened.Name, opened.Kind, opened.BranchId, opened.AllowAllUsers)
            != (device.Status, device.Name, device.Kind, device.BranchId, device.AllowAllUsers)
        || AccessEdits.Differs(opened.AllowedUserIds ?? [], device.AllowedUsers.Select(u => u.UserId));

    /// <summary>Takes a device out of use; its open sessions fail their next request.</summary>
    private static Task<IResult> RevokeAsync(
        Guid id, RequestDevice current, IdentityModuleDbContext db, EscalationGuard guard, CancellationToken cancellationToken) =>
        db.OfDeviceAsync(id, () => RevokeHeldAsync(id, current, db, guard, cancellationToken), cancellationToken);

    private static async Task<IResult> RevokeHeldAsync(
        Guid id, RequestDevice current, IdentityModuleDbContext db, EscalationGuard guard, CancellationToken cancellationToken)
    {
        var device = await db.RegisteredDevices.Include(d => d.AllowedUsers).SingleOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (device is null)
        {
            return Results.NotFound();
        }

        if (await guard.ProtectAdministratorDeviceAsync(device, revoking: true) is { } refused)
        {
            return refused;
        }

        if (current.Id == id)
        {
            return ApiProblems.Validation("id", "Kullandığınız cihazı iptal edemezsiniz; başka bir cihazdan iptal edin.");
        }

        device.Status = DeviceStatus.Revoked;
        await db.SaveChangesAsync(cancellationToken);

        // Of the desktop app; approved again one day, the device starts without any. A browser's sessions are in no table and fail on the device.
        await db.DesktopSessions.Where(s => s.DeviceId == id).ExecuteDeleteAsync(cancellationToken);
        return Results.NoContent();
    }

    private static string KindInHandMessage(Channels wanted) =>
        $"Kullandığınız cihazın türünü {(wanted == Channels.Phone ? "Telefon" : "Bilgisayar")} yapamazsınız: o türde giriş yetkiniz yok, oturumunuz kapanırdı.";

    private static Guid? CurrentUserId(ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
}
