using System.Net;

namespace Otomasyon.Web.Http;

/// <summary>
/// When an API call answers 401 (session expired, user made inactive, password reset), the user is no
/// longer signed in: tell the authentication state (<see cref="ISessionEndListener"/>) so the router sends them to the sign-in page.
/// A 403 can mean a missing feature permission or a dead session (device revoked, login permission
/// taken away); the profile endpoint tells them apart, and a passing fault of that check signs nobody out.
/// The sign-in endpoints themselves are left alone.
/// <para>
/// The requests of a live connection count only while that is in use (<paramref name="inUse"/>, asked when an answer is there): over long
/// polling its closing is refused after every sign-out, and in the browser that answer may come when the next person is signed in.
/// </para>
/// </summary>
public sealed class SessionExpiryHandler(Func<ISessionEndListener> listener, Func<bool>? inUse = null) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);
        if (IsAuthCall(request.RequestUri) || !Counts())
        {
            return response;
        }

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            MarkSignedOut();
        }
        else if (response.StatusCode == HttpStatusCode.Forbidden && request.RequestUri is { } uri && await SessionIsDeadAsync(uri, cancellationToken) && Counts())
        {
            MarkSignedOut();
        }

        return response;
    }

    /// <summary>Whether an answer that is there now still says something about who is signed in.</summary>
    private bool Counts() => inUse is null || inUse();

    private async Task<bool> SessionIsDeadAsync(Uri uri, CancellationToken cancellationToken)
    {
        try
        {
            using var profile = new HttpRequestMessage(HttpMethod.Get, new Uri(uri, "/api/auth/me"));
            using var me = await base.SendAsync(profile, cancellationToken);
            return me.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;
        }
        catch (HttpRequestException)
        {
            return false; // Not reached: it said nothing about the session, and the caller still gets the 403.
        }
    }

    // Asked for on demand: the listener itself uses an HttpClient that goes through this handler.
    private void MarkSignedOut() => listener().MarkSignedOut();

    private static bool IsAuthCall(Uri? uri) =>
        uri is not null && uri.AbsolutePath.StartsWith("/api/auth/", StringComparison.OrdinalIgnoreCase);
}
