using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Primitives;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The desktop app's way out (ADR 0004): the token alone closes its session, whoever it belonged to, whoever has gone meanwhile and
/// whatever else happens to that session at the same moment.
/// </summary>
public sealed class DesktopSignOutTests(DesktopApiFactory factory) : IClassFixture<DesktopApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The app sends its sign-out and ends: nobody waits for the answer any more when the request arrives, or when the server first asks the
    /// database about the session.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_sign_out_is_carried_out_though_the_app_has_gone_meanwhile(bool onArrival)
    {
        var (app, _, user) = await SignedInAsync(onArrival ? "cikip.hemen.giden" : "cikip.giden");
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
        if (onArrival)
        {
            gone.Cancel();
        }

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

    /// <summary>
    /// An administrator takes the device out of use in the same instant. Both are after the one row: coming to it over an index of its own
    /// each, and then wanting the other's, one of them would be ended by SQL Server (deadlock 1205).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_sign_out_beside_the_revocation_of_its_device_is_carried_out_and_so_is_the_revocation(bool revokedFirst)
    {
        var admin = await factory.AdministratorAsync();
        var (app, deviceId, user) = await SignedInAsync(revokedFirst ? "iptalden.sonra.cikan" : "iptalden.once.cikan");
        Task<HttpResponseMessage> RevokeAsync() => admin.PostAsJsonAsync($"/api/devices/{deviceId}/revoke", new { });

        var statuses = revokedFirst ? await AtOnceAsync(user.Id, RevokeAsync, app.LogoutAsync) : await AtOnceAsync(user.Id, app.LogoutAsync, RevokeAsync);

        Assert.Equal([204, 204], statuses);
        Assert.Equal((HttpStatusCode.Unauthorized, 0), (await app.MeAsync(), await DesktopDevices.SessionsOfAsync(factory, user.Id)));
        app.Dispose();
    }

    /// <summary>The same with somebody's sign-in, which clears away the sessions that ran out, this one among them.</summary>
    [Fact]
    public async Task A_sign_out_beside_the_clearing_of_its_session_is_carried_out_and_so_is_the_sign_in()
    {
        var (app, _, user) = await SignedInAsync("suresi.dolunca.cikan");
        var (other, _, colleague) = await SignedInAsync("o.sirada.giren");
        try
        {
            factory.Clock.Offset = TimeSpan.FromHours(11);

            var statuses = await AtOnceAsync(user.Id, () => other.LoginAsync(colleague.UserName, TestUsers.Password), app.LogoutAsync);

            Assert.Equal([200, 204], statuses);
            Assert.Equal(0, await DesktopDevices.SessionsOfAsync(factory, user.Id));
        }
        finally
        {
            factory.Clock.Offset = TimeSpan.Zero;
            app.Dispose();
            other.Dispose();
        }
    }

    /// <summary>
    /// The statuses of requests that meet at the user's session, whatever else the computer is doing: its row, but no index of it, is held
    /// until each of them has come as far as it can, one after the other.
    /// </summary>
    private async Task<List<int>> AtOnceAsync(Guid userId, params Func<Task<HttpResponseMessage>>[] requests)
    {
        await using var connection = new SqlConnection(factory.DatabaseConnection);
        await connection.OpenAsync(Ct);
        await using var holding = (SqlTransaction)await connection.BeginTransactionAsync(Ct);
        async Task<object?> SqlAsync(string sql)
        {
            await using var command = new SqlCommand(sql, connection, holding);
            return await command.ExecuteScalarAsync(Ct);
        }

        var session = await SqlAsync($"SELECT [Id] FROM [identity].[DesktopSessions] WHERE [UserId] = '{userId}'");
        Assert.NotNull(await SqlAsync($"SELECT [LastUsedAt] FROM [identity].[DesktopSessions] WITH (UPDLOCK, ROWLOCK, INDEX([PK_DesktopSessions])) WHERE [Id] = '{session}'"));
        List<Task<HttpResponseMessage>> running = [];
        foreach (var request in requests)
        {
            running.Add(request());
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (await DesktopDevices.HeldUpAsync(factory) < running.Count)
            {
                Assert.True(DateTime.UtcNow < deadline, $"Request {running.Count} never waited.");
                await Task.Delay(20, Ct);
            }
        }

        await holding.CommitAsync(Ct);
        List<int> statuses = [];
        foreach (var sent in running)
        {
            using var answer = await sent;
            statuses.Add((int)answer.StatusCode);
        }

        return statuses;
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
