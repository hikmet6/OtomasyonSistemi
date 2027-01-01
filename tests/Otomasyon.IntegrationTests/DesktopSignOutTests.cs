using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The desktop app's way out (ADR 0004): the token alone closes its session, whoever it belonged to and whoever has gone meanwhile.
/// </summary>
public sealed class DesktopSignOutTests(DesktopApiFactory factory) : IClassFixture<DesktopApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The app sends its sign-out and ends: by the time the server first asks the database about the session, nobody waits for the answer.</summary>
    [Fact]
    public async Task A_sign_out_is_carried_out_though_the_app_has_gone_meanwhile()
    {
        var (app, _, user) = await SignedInAsync("cikip.giden");
        using var gone = new CancellationTokenSource();
        using var counter = new CommandCounter(factory, "IdentityModuleDbContext")
        {
            Before = sql =>
            {
                if (sql.Contains("[DesktopSessions]", StringComparison.Ordinal))
                {
                    gone.Cancel();
                }
            },
        };

        var status = await SignOutAsync([$"Bearer {app.AccessToken}"], gone.Token);

        Assert.True(gone.IsCancellationRequested);
        Assert.Equal((204, 0), (status, await DesktopDevices.SessionsOfAsync(factory, user.Id)));
        Assert.Equal(HttpStatusCode.Unauthorized, await app.MeAsync());
        app.Dispose();
    }

    /// <summary>A sign-out is no use of the session, and who had it is not asked there.</summary>
    [Fact]
    public async Task The_way_out_asks_about_nobody()
    {
        var (app, _, _) = await SignedInAsync("sorulmadan.cikan");
        try
        {
            factory.Clock.Offset = TimeSpan.FromMinutes(6); // late enough for a use to be written
            using var counter = new CommandCounter(factory, "IdentityModuleDbContext");

            using var logout = await app.LogoutAsync();

            Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
            Assert.NotEmpty(counter.Texts);
            Assert.DoesNotContain(counter.Texts, t => t.Contains("AspNet", StringComparison.Ordinal) || t.Contains("UPDATE ", StringComparison.Ordinal));
        }
        finally
        {
            factory.Clock.Offset = TimeSpan.Zero;
            app.Dispose();
        }
    }

    /// <summary>There is nothing the app could do about another answer; and nobody else's session ends with it.</summary>
    [Fact]
    public async Task Whatever_the_token_is_the_answer_is_the_same()
    {
        var (app, _, user) = await SignedInAsync("anahtarsiz.cikan");
        var token = app.AccessToken!;
        var unknown = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        string[][] headers =
        [
            [], ["Bearer"], ["Bearer "], ["Bearer bozuk"], [$"Bearer {unknown}"], [$"Bearer {token[..^1]}"], [$"Bearer {token}="],
            [$"Bearer {token}", $"Bearer {token}"], ["Basic YTpi"], ["Basic YTpi", $"Bearer {token}"],
        ];

        List<int> statuses = [];
        foreach (var header in headers)
        {
            statuses.Add(await SignOutAsync(header, Ct));
        }

        Assert.All(statuses, status => Assert.Equal(204, status));
        Assert.Equal((HttpStatusCode.OK, 1), (await app.MeAsync(), await DesktopDevices.SessionsOfAsync(factory, user.Id)));

        // Alive, then dead.
        Assert.Equal(204, await SignOutAsync([$"Bearer {token}"], Ct));
        Assert.Equal(204, await SignOutAsync([$"Bearer {token}"], Ct));
        Assert.Equal((HttpStatusCode.Unauthorized, 0), (await app.MeAsync(), await DesktopDevices.SessionsOfAsync(factory, user.Id)));
        app.Dispose();
    }

    private async Task<(DesktopClient App, Guid DeviceId, UserSummary User)> SignedInAsync(string userName)
    {
        var admin = await factory.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, userName, []);
        var (app, deviceId) = await DesktopDevices.SignedInAsync(factory, admin, user.UserName);
        return (app, deviceId, user);
    }

    /// <summary>A sign-out put to the server as it is, whose caller goes away with <paramref name="caller"/>; its status is there when the server is done.</summary>
    private async Task<int> SignOutAsync(string[] authorization, CancellationToken caller)
    {
        var answer = await factory.Server.SendAsync(
            http =>
            {
                (http.Request.Method, http.Request.Scheme, http.Request.Host) = ("POST", "https", new HostString("localhost"));
                http.Request.Path = DesktopClient.LogoutPath;
                if (authorization.Length > 0)
                {
                    http.Request.Headers.Authorization = new StringValues(authorization);
                }
            },
            caller);
        Assert.False(answer.Response.Headers.ContainsKey("Set-Cookie"));
        return answer.Response.StatusCode;
    }
}
