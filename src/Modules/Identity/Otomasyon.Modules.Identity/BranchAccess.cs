using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Persistence;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Identity;

/// <summary>
/// Answers other modules' questions about a user's access to a location. Members of the administrator role may
/// operate at every existing location, like they hold every permission; for everyone else only the access an
/// administrator granted counts. An inactive or unknown user has none.
/// </summary>
internal sealed class BranchAccess(IdentityModuleDbContext db, IBranchDirectory branches) : IBranchAccess
{
    public async Task<bool> CanViewAsync(Guid userId, Guid branchId, CancellationToken cancellationToken = default) =>
        await LevelAsync(userId, branchId, cancellationToken) is not null;

    public async Task<bool> CanOperateAsync(Guid userId, Guid branchId, CancellationToken cancellationToken = default) =>
        await LevelAsync(userId, branchId, cancellationToken) == BranchAccessLevel.Operate;

    public async Task<IReadOnlyList<UserBranchAccessEntry>> ListAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        if (!await IsActiveAsync(userId, cancellationToken))
        {
            return [];
        }

        if (await IsAdministratorAsync(userId, cancellationToken))
        {
            return [.. (await branches.ListAsync(cancellationToken)).Select(b => new UserBranchAccessEntry(b.Id, BranchAccessLevel.Operate))];
        }

        return await db.BranchAccess
            .Where(a => a.UserId == userId)
            .Select(a => new UserBranchAccessEntry(a.BranchId, a.Level))
            .ToListAsync(cancellationToken);
    }

    private async Task<BranchAccessLevel?> LevelAsync(Guid userId, Guid branchId, CancellationToken cancellationToken)
    {
        if (!await IsActiveAsync(userId, cancellationToken))
        {
            return null;
        }

        if (await IsAdministratorAsync(userId, cancellationToken))
        {
            return await branches.ExistsAsync(branchId, cancellationToken) ? BranchAccessLevel.Operate : null;
        }

        return await db.BranchAccess
            .Where(a => a.UserId == userId && a.BranchId == branchId)
            .Select(a => (BranchAccessLevel?)a.Level)
            .SingleOrDefaultAsync(cancellationToken);
    }

    private Task<bool> IsActiveAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Users.AnyAsync(u => u.Id == userId && u.IsActive, cancellationToken);

    private Task<bool> IsAdministratorAsync(Guid userId, CancellationToken cancellationToken) => (
        from membership in db.UserRoles
        join role in db.Roles on membership.RoleId equals role.Id
        where membership.UserId == userId && role.Name == IdentitySetup.AdministratorRole
        select membership.UserId).AnyAsync(cancellationToken);
}
