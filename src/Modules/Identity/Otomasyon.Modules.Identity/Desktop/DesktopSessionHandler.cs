using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.Modules.Identity.Desktop;

internal sealed class DesktopSessionOptions : AuthenticationSchemeOptions
{
    /// <summary>How long a session lasts after it was used last.</summary>
    public TimeSpan Lifetime { get; set; }
}

/// <summary>
/// Lets a request in by the token in its <c>Authorization</c> header (ADR 0034). The session is looked up with every request, as the
/// cookie's is checked with every one: signed out, expired, the device revoked, the user passive or with a new password, and the next
/// request gets 401. Only the sign-out lets nobody in (<see cref="DesktopSignOut"/>). The principal is made like the cookie's. A refusal
/// is the bare status, which the base class answers.
/// </summary>
internal sealed class DesktopSessionHandler(
    IOptionsMonitor<DesktopSessionOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    DesktopSessions sessions,
    UserManager<AppUser> users,
    IUserClaimsPrincipalFactory<AppUser> principals) : AuthenticationHandler<DesktopSessionOptions>(options, logger, encoder)
{
    public const string SchemeName = "Otomasyon.DesktopSession";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (Context.GetEndpoint()?.Metadata.GetMetadata<DesktopSignOut>() is not null || DesktopSessionToken.HashOf(Request) is not { } hash)
        {
            return AuthenticateResult.NoResult();
        }

        if (await sessions.FindAsync(hash, Context.RequestAborted) is not { } session)
        {
            return AuthenticateResult.Fail("There is no such session, or it is over.");
        }

        var user = await users.FindByIdAsync(session.UserId.ToString());
        if (user is not { IsActive: true } || !string.Equals(user.SecurityStamp, session.SecurityStamp, StringComparison.Ordinal))
        {
            return AuthenticateResult.Fail("The user of the session is passive, or has been signed out everywhere.");
        }

        await sessions.NoteUseAsync(session);
        var principal = await principals.CreateAsync(user);
        principal.AddIdentity(DesktopRequest.IdentityOf(session.Id, session.DeviceId));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name));
    }
}
