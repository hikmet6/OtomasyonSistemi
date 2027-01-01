using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Http;
using Otomasyon.Web.Ui.Auth;

namespace Otomasyon.Web.Client;

/// <summary>
/// Learns who is signed in from the API's session cookie (the browser sends it on same-origin calls)
/// and signs in and out through the API.
/// </summary>
internal sealed class CookieAuthenticationStateProvider(HttpClient http) : AuthenticationStateProvider, IAuthClient, ISessionEndListener
{
    private static readonly AuthenticationState Anonymous = new(new ClaimsPrincipal(new ClaimsIdentity()));

    public override async Task<AuthenticationState> GetAuthenticationStateAsync()
    {
        try
        {
            using var response = await http.GetAsync("api/auth/me");
            if (!response.IsSuccessStatusCode)
            {
                return Anonymous;
            }

            var user = await response.Content.ReadFromJsonAsync<CurrentUserResponse>();
            return user is null ? Anonymous : new AuthenticationState(user.ToPrincipal());
        }
        catch (HttpRequestException)
        {
            return Anonymous;
        }
    }

    public async Task<LoginOutcome> LoginAsync(string userName, string password)
    {
        try
        {
            using var response = await http.PostAsJsonAsync("api/auth/login", new LoginRequest(userName, password));
            var outcome = await LoginAnswer.OutcomeAsync(response);
            if (outcome == LoginOutcome.Succeeded)
            {
                NotifyAuthenticationStateChanged(GetAuthenticationStateAsync());
            }

            return outcome;
        }
        catch (HttpRequestException)
        {
            return LoginOutcome.Failed;
        }
    }

    public async Task LogoutAsync()
    {
        using var _ = await http.PostAsync("api/auth/logout", content: null);
        MarkSignedOut();
    }

    /// <summary>Called when the API rejects the session mid-use, so screens and the router see the user as signed out.</summary>
    public void MarkSignedOut() => NotifyAuthenticationStateChanged(Task.FromResult(Anonymous));
}
