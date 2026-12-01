using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Persistence;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Identity;

/// <summary>
/// Answers other modules' questions about a user's access to a location. Members of the administrator
/// role may operate at every existing location, like they hold every permission; for everyone else
/// only the access an administrator granted counts. An inactive or unknown user has none.
/// </summary>
internal sealed class BranchAccess(IdentityModuleDbContext db, IBranchDirectory branches) : IBranchAccess
{
    public async Task<bool> CanViewAsync(Guid userId, Guid branchId, CancellationToken cancellationToken = default) =>
        await LevelAsync(userId, branchId, cancellationToken) is not null;

    public async Task<bool> CanOperateAsync(Guid userId, Guid branchId, CancellationToken cancellationToken = default) =>
        await LevelAsync(userId, branchId, cancellationToken) == BranchAccessLevel.Operate;

    private async Task<BranchAccessLevel?> LevelAsync(Guid userId, Guid branchId, CancellationToken cancellationToken)
    {
        if (!await db.Users.AnyAsync(u => u.Id == userId && u.IsActive, cancellationToken))
        {
            return null;
        }

        var administrator = await (
            from membership in db.UserRoles
            join role in db.Roles on membership.RoleId equals role.Id
            where membership.UserId == userId && role.Name == IdentitySetup.AdministratorRole
            select membership.UserId).AnyAsync(cancellationToken);
        if (administrator)
        {
            return await branches.ExistsAsync(branchId, cancellationToken) ? BranchAccessLevel.Operate : null;
        }

        return await db.BranchAccess
            .Where(a => a.UserId == userId && a.BranchId == branchId)
            .Select(a => (BranchAccessLevel?)a.Level)
            .SingleOrDefaultAsync(cancellationToken);
    }
}
