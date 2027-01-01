using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Http;

namespace Otomasyon.Desktop.Core.People;

/// <summary>
/// Who the screens of a workspace are for: the person its last sign-in answered with, without asking the server. It never becomes nobody, also when
/// the session ends: that is the window's matter, and a page that lost its person would lose what was typed on it.
/// </summary>
internal sealed class WorkspacePerson(CurrentUserResponse user) : AuthenticationStateProvider
{
    private AuthenticationState state = new(user.ToPrincipal());

    public ClaimsPrincipal Principal => state.User;

    /// <summary>The same person after another sign-in, whose permissions may be others.</summary>
    public void Become(CurrentUserResponse user)
    {
        state = new AuthenticationState(user.ToPrincipal());
        NotifyAuthenticationStateChanged(GetAuthenticationStateAsync());
    }

    public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(state);
}
