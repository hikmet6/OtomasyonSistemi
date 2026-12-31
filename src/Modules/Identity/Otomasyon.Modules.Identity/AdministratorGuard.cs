using Microsoft.AspNetCore.Identity;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.Modules.Identity;

/// <summary>
/// Keeps the system manageable: someone active must always hold the Yönetici role, and that role's
/// members cannot be given personal denies (the role holds every permission by definition).
/// </summary>
internal static class AdministratorGuard
{
    public static Task<bool> IsAdministratorAsync(UserManager<AppUser> users, AppUser user) =>
        users.IsInRoleAsync(user, IdentitySetup.AdministratorRole);

    /// <summary>Only sure under <see cref="AccessEdits.OfAdministratorsAsync"/>: otherwise the other administrators may be stepping down right now.</summary>
    public static async Task<bool> IsLastActiveAdministratorAsync(UserManager<AppUser> users, AppUser user)
    {
        var activeAdministrators = (await users.GetUsersInRoleAsync(IdentitySetup.AdministratorRole)).Where(u => u.IsActive).ToList();
        return activeAdministrators.Count == 1 && activeAdministrators[0].Id == user.Id;
    }
}
