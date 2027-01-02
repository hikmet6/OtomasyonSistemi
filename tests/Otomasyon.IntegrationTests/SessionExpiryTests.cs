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
        using var http = new HttpClient(new SessionExpiryHandler(services.GetRequiredService<ISessionEndListener>) { InnerHandler = new Server(profile) }) { BaseAddress = new Uri("https://localhost") };

        using var refused = await http.GetAsync("api/roles", TestContext.Current.CancellationToken);

        Assert.Equal((HttpStatusCode.Forbidden, signedOut ? 1 : 0), (refused.StatusCode, signOuts)); // the screen still gets its own answer
    }

    /// <summary>The listener itself uses a client that goes through the handler: asked for earlier, each would wait for the other to be made.</summary>
    [Theory]
    [InlineData("api/roles", HttpStatusCode.OK, 0)]
    [InlineData("api/roles", HttpStatusCode.Unauthorized, 1)]
    [InlineData("api/auth/login", HttpStatusCode.Unauthorized, 0)]
    public async Task The_listener_is_asked_for_only_when_a_session_ends(string path, HttpStatusCode answer, int times)
    {
        var (asked, signOuts) = (0, 0);
        using var http = new HttpClient(new SessionExpiryHandler(Listener) { InnerHandler = new Server(answer, answer) }) { BaseAddress = new Uri("https://localhost") };

        using var answered = await http.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal((answer, times, times), (answered.StatusCode, asked, signOuts));

        ISessionEndListener Listener()
        {
            asked++;
            return new Ended(() => signOuts++);
        }
    }

    /// <summary>
    /// A live connection is stopped at the sign-out. What its requests are answered from then on is said to whoever is signed in by now, and a
    /// question about the session would be answered for them.
    /// </summary>
    /// <param name="stoppedDuring">The request that is on its way when the connection is stopped; null for one that stays in use.</param>
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, null, 0, 1)]
    [InlineData(HttpStatusCode.Forbidden, null, 1, 1)]
    [InlineData(HttpStatusCode.Unauthorized, "/api/live", 0, 0)]
    [InlineData(HttpStatusCode.Forbidden, "/api/live", 0, 0)]
    [InlineData(HttpStatusCode.Forbidden, "/api/auth/me", 1, 0)]
    public async Task What_a_live_connection_is_answered_counts_only_while_it_is_in_use(HttpStatusCode answer, string? stoppedDuring, int questions, int signOuts)
    {
        var (inUse, asked, ended) = (true, 0, 0);
        using var http = new HttpClient(new SessionExpiryHandler(() => new Ended(() => ended++), () => inUse) { InnerHandler = new Refusing(Answer) });

        using var refused = await http.DeleteAsync("https://localhost/api/live", TestContext.Current.CancellationToken);

        Assert.Equal((answer, questions, signOuts), (refused.StatusCode, asked, ended));

        HttpStatusCode Answer(string path)
        {
            inUse &= path != stoppedDuring;
            if (path != "/api/auth/me")
            {
                return answer;
            }

            asked++;
            return HttpStatusCode.Unauthorized;
        }
    }

    private sealed class Ended(Action tell) : ISessionEndListener
    {
        public void MarkSignedOut() => tell();
    }

    /// <summary>Refuses every call, or answers it as told; the profile answers as told too, or cannot be reached at all.</summary>
    private sealed class Server(HttpStatusCode? profile, HttpStatusCode others = HttpStatusCode.Forbidden) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            request.RequestUri!.AbsolutePath != "/api/auth/me" ? Task.FromResult(new HttpResponseMessage(others))
            : profile is { } status ? Task.FromResult(new HttpResponseMessage(status))
            : throw new HttpRequestException("The network is gone.");
    }

    private sealed class Refusing(Func<string, HttpStatusCode> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(answer(request.RequestUri!.AbsolutePath)));
    }
}
