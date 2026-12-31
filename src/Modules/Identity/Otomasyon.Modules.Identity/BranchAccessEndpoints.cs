using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Modules.Identity.Persistence;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Identity;

/// <summary>A user's access to locations: View or Operate, per location.</summary>
internal static class BranchAccessEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var access = api.MapGroup("/users/{id:guid}/branch-access");
        access.MapGet("/", GetAsync).RequireAuthorization(PermissionPolicy.For(IdentityPermissions.UsersView));
        access.MapPut("/", SetAsync).RequireAuthorization(PermissionPolicy.For(IdentityPermissions.UsersManage)).PublishesLive(LiveTopic.Access);
    }

    private static async Task<IResult> GetAsync(Guid id, IdentityModuleDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Users.AnyAsync(u => u.Id == id, cancellationToken))
        {
            return Results.NotFound();
        }

        return Results.Ok(await db.BranchAccess
            .AsNoTracking()
            .Where(a => a.UserId == id)
            .OrderBy(a => a.BranchId)
            .Select(a => new UserBranchAccessEntry(a.BranchId, a.Level))
            .ToListAsync(cancellationToken));
    }

    /// <summary>Replaces the user's access with the given list; every location must exist.</summary>
    private static Task<IResult> SetAsync(
        Guid id,
        SetUserBranchAccessRequest request,
        IdentityModuleDbContext db,
        IBranchDirectory branches,
        EscalationGuard guard,
        CancellationToken cancellationToken) =>
        db.OfUserAsync(id, () => SetHeldAsync(id, request, db, branches, guard, cancellationToken), cancellationToken);

    private static async Task<IResult> SetHeldAsync(
        Guid id,
        SetUserBranchAccessRequest request,
        IdentityModuleDbContext db,
        IBranchDirectory branches,
        EscalationGuard guard,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.FindAsync([id], cancellationToken);
        if (user is null)
        {
            return Results.NotFound();
        }

        if (await guard.ProtectAdministratorAsync(user) is { } refused)
        {
            return refused;
        }

        // Only what changed is written, so unchanged entries keep who granted them and when.
        var stored = await db.BranchAccess.Where(a => a.UserId == id).ToDictionaryAsync(a => a.BranchId, cancellationToken);
        if (AccessEdits.Differs(request.Opened, stored.Values.Select(a => new UserBranchAccessEntry(a.BranchId, a.Level))))
        {
            return ApiProblems.Conflict("Kullanıcının lokasyon erişimi siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.");
        }

        var wanted = request.Access ?? [];
        if (wanted.Any(entry => !Enum.IsDefined(entry.Level)))
        {
            return ApiProblems.Validation("access", "Erişim düzeyi Görüntüle ya da İşlem olmalı.");
        }

        if (wanted.Select(entry => entry.BranchId).Distinct().Count() != wanted.Count)
        {
            return ApiProblems.Validation("access", "Aynı lokasyon birden çok kez verilemez.");
        }

        var existing = (await branches.ListAsync(cancellationToken)).Select(b => b.Id).ToHashSet();
        if (wanted.Any(entry => !existing.Contains(entry.BranchId)))
        {
            return ApiProblems.Validation("access", "Böyle bir lokasyon yok.");
        }

        if (await guard.CheckBranchAccessAsync(stored.ToDictionary(a => a.Key, a => a.Value.Level), wanted, cancellationToken) is { } beyondOwn)
        {
            return beyondOwn;
        }
        foreach (var entry in wanted)
        {
            if (stored.Remove(entry.BranchId, out var current))
            {
                current.Level = entry.Level;
            }
            else
            {
                db.BranchAccess.Add(new UserBranchAccess { UserId = id, BranchId = entry.BranchId, Level = entry.Level });
            }
        }

        db.BranchAccess.RemoveRange(stored.Values);
        await db.SaveChangesAsync(cancellationToken);
        return Results.NoContent();
    }
}
