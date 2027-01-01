using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Otomasyon.IntegrationTests;
using Otomasyon.Web.Ui.Auth;

namespace Otomasyon.Desktop.Tests.Pages;

/// <summary>
/// A person who signs in again while the page stays, as the window does it when a session has ended; the permissions may be others by then. In the browser
/// another sign-in loads the page anew.
/// </summary>
internal sealed class StagePerson(params string[] permissions) : AuthenticationStateProvider
{
    private Task<AuthenticationState> state = With(permissions);

    public override Task<AuthenticationState> GetAuthenticationStateAsync() => state;

    /// <summary>Draws the component for the person of the screen's services.</summary>
    public static Task<HtmlRootComponent> ShowAsync<T>(ComponentRenderer screen, Dictionary<string, object?> parameters) where T : IComponent =>
        screen.ShowAsync<CascadingAuthenticationState>(new()
        {
            [nameof(CascadingAuthenticationState.ChildContent)] = (RenderFragment)(page =>
            {
                page.OpenComponent<T>(0);
                page.AddMultipleAttributes(1, parameters!);
                page.CloseComponent();
            }),
        });

    public Task SignInAgainAsync(params string[] permissionsNow)
    {
        state = With(permissionsNow);
        NotifyAuthenticationStateChanged(state);
        return state;
    }

    private static Task<AuthenticationState> With(string[] permissions) =>
        Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(permissions.Select(permission => new Claim(UserClaims.Permission, permission)), "test"))));
}
