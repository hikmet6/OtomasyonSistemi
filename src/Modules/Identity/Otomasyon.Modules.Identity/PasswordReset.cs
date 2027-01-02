using Microsoft.AspNetCore.Identity;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.Modules.Identity;

/// <summary>A new password somebody else gives a user. The caller holds the user's row (<see cref="AccessEdits"/>).</summary>
internal static class PasswordReset
{
    public static async Task<IdentityResult> RunAsync(
        UserManager<AppUser> users, DeviceAttempts attempts, AppUser user, string newPassword, CancellationToken cancellationToken)
    {
        // The token route validates the new password before touching the old one and renews the
        // security stamp, which ends the user's open sessions.
        var token = await users.GeneratePasswordResetTokenAsync(user);
        var result = await users.ResetPasswordAsync(user, token, newPassword);
        if (result.Succeeded)
        {
            // An administrator handing out a new password also lifts what the wrong ones did.
            await attempts.ForgetAsync(user.Id, cancellationToken);
        }

        return result;
    }
}
