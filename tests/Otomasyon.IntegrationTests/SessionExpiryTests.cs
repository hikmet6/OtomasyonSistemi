using System.Net;
using System.Reflection;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Web.Http;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// After a 403 the web client asks the profile endpoint whether the session is dead: only its answer "not signed in" (401, or
/// 403 when the login permission is gone) signs the user out, never a passing fault. The authentication
/// state is internal to the WebAssembly project (whose <c>Program</c> would clash with the API's), so it is reached by reflection. Pure.
/// </summary>
public sealed class SessionExpiryTests
{
    [Theory]
    [InlineData(HttpStatusCode.OK, false)]
    [InlineData(HttpStatusCode.Unauthorized, true)]
    [InlineData(HttpStatusCode.Forbidden, true)]
    [InlineData(HttpStatusCode.InternalServerError, false)]
    [InlineData(HttpStatusCode.ServiceUnavailable, false)]
    [InlineData(HttpStatusCode.TooManyRequests, false)]
    [InlineData(null, false)]
    public async Task A_refusal_signs_out_only_when_the_profile_says_not_signed_in(HttpStatusCode? profile, bool signedOut)
    {
        var provider = Assembly.Load("Otomasyon.Web.Client").GetType("Otomasyon.Web.Client.CookieAuthenticationStateProvider", throwOnError: true)!;
        await using var services = new ServiceCollection().AddSingleton(new HttpClient()).AddSingleton(provider)
            .AddSingleton(sp => (ISessionEndListener)sp.GetRequiredService(provider)).BuildServiceProvider();
        var signOuts = 0;
        ((AuthenticationStateProvider)services.GetRequiredService(provider)).AuthenticationStateChanged += _ => signOuts++;
        using var http = new HttpClient(new SessionExpiryHandler(services) { InnerHandler = new Server(profile) }) { BaseAddress = new Uri("https://localhost") };

        using var refused = await http.GetAsync("api/roles", TestContext.Current.CancellationToken);

        Assert.Equal((HttpStatusCode.Forbidden, signedOut ? 1 : 0), (refused.StatusCode, signOuts)); // the screen still gets its own answer
    }

    /// <summary>Refuses every call; the profile answers as told, or cannot be reached at all.</summary>
    private sealed class Server(HttpStatusCode? profile) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            request.RequestUri!.AbsolutePath != "/api/auth/me" ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden))
            : profile is { } status ? Task.FromResult(new HttpResponseMessage(status))
            : throw new HttpRequestException("The network is gone.");
    }
}
