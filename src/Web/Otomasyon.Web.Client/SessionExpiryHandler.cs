using System.Net;

namespace Otomasyon.Web.Client;

/// <summary>
/// When an API call answers 401 (session expired, user made inactive, password reset), the user is no
/// longer signed in: tell the authentication state so the router sends them to the sign-in page.
/// A 403 can mean a missing feature permission or a dead session (device revoked, login permission
/// taken away); the profile endpoint tells them apart. The sign-in endpoints themselves are left alone.
/// </summary>
internal sealed class SessionExpiryHandler(IServiceProvider services) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);
        if (IsAuthCall(request.RequestUri))
        {
            return response;
        }

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            MarkSignedOut();
        }
        else if (response.StatusCode == HttpStatusCode.Forbidden && request.RequestUri is { } uri)
        {
            using var me = await base.SendAsync(new HttpRequestMessage(HttpMethod.Get, new Uri(uri, "/api/auth/me")), cancellationToken);
            if (!me.IsSuccessStatusCode)
            {
                MarkSignedOut();
            }
        }

        return response;
    }

    // Resolved on demand: the provider itself uses an HttpClient that goes through this handler.
    private void MarkSignedOut() =>
        ((CookieAuthenticationStateProvider)services.GetService(typeof(CookieAuthenticationStateProvider))!).MarkSignedOut();

    private static bool IsAuthCall(Uri? uri) =>
        uri is not null && uri.AbsolutePath.StartsWith("/api/auth/", StringComparison.OrdinalIgnoreCase);
}
