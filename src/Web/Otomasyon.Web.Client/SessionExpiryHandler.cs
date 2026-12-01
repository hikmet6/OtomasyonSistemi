using System.Net;

namespace Otomasyon.Web.Client;

/// <summary>
/// When an API call answers 401 (session expired, user made inactive, password reset), the user is no
/// longer signed in: tell the authentication state so the router sends them to the sign-in page.
/// The sign-in endpoints themselves answer 401 for a wrong password and are left alone.
/// </summary>
internal sealed class SessionExpiryHandler(IServiceProvider services) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);

        if (response.StatusCode == HttpStatusCode.Unauthorized && !IsAuthCall(request.RequestUri))
        {
            // Resolved on demand: the provider itself uses an HttpClient that goes through this handler.
            ((CookieAuthenticationStateProvider)services.GetService(typeof(CookieAuthenticationStateProvider))!).MarkSignedOut();
        }

        return response;
    }

    private static bool IsAuthCall(Uri? uri) =>
        uri is not null && uri.AbsolutePath.StartsWith("/api/auth/", StringComparison.OrdinalIgnoreCase);
}
