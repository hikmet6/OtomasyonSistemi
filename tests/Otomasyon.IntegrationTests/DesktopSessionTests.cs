using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Primitives;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Sessions are shorter here than they are without the setting.</summary>
public sealed class ShortSessionApiFactory : DesktopApiFactory
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(2);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Identity:SessionHours", $"{Lifetime.TotalHours}");
    }
}

/// <summary>
/// A session of the desktop app after its sign-in (ADR 0004): what counts as its token, how long it lasts, what ends it, and that it
/// never mixes with a browser's.
/// </summary>
public sealed class DesktopSessionTests(DesktopApiFactory factory) : IClassFixture<DesktopApiFactory>
{
    private const string Me = "/api/auth/me";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_a_session_the_answer_is_the_bare_status()
    {
        using var app = new DesktopClient(factory) { AccessToken = Unknown() };

        using var me = await app.GetAsync(Me);

        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        Assert.Null(me.Headers.Location);
    }

    /// <summary>Refused at once: no cookie helps, and the database is not asked about what cannot be a token.</summary>
    [Fact]
    public async Task What_is_no_token_is_refused_without_asking_the_database()
    {
        var admin = await factory.AdministratorAsync();
        var (app, _) = await SignedInAsync("bozuk.anahtar");
        var token = app.AccessToken!;
        string[] headers =
        [
            "Bearer", "Bearer ", "Bearer x", "bearer bozuk", $"Bearer {token}=", $"Bearer  {token}", $"Bearer {token} ek", $"Bearer {token[..^1]}",
            $"Bearer {new string('+', 43)}", $"Bearer {new string('ş', 43)}", $"Bearer {new string('A', 7000)}", $"Bearer {token},Bearer {token}",
        ];

        using var counter = new CommandCounter(factory, "IdentityModuleDbContext");
        foreach (var header in headers)
        {
            Assert.Equal((header, 401), (header, await StatusAsync(Me, admin.CookieHeader, [header])));
        }

        // Two headers, also when one of them alone would do.
        Assert.Equal(401, await StatusAsync(Me, admin.CookieHeader, [$"Bearer {token}", $"Bearer {token}"]));
        Assert.Equal(401, await StatusAsync(Me, admin.CookieHeader, ["Basic YTpi", $"Bearer {token}"]));
        Assert.Equal(0, counter.Count);

        Assert.Equal(200, await StatusAsync(Me, null, [$"Bearer {token}"]));
        Assert.Equal(200, await StatusAsync(Me, null, [$"bearer {token}"]));
        app.Dispose();
    }

    /// <summary>Addresses end up in logs, so a token there opens nothing, on the hub neither.</summary>
    [Fact]
    public async Task A_token_in_the_address_is_not_looked_at()
    {
        var (app, _) = await SignedInAsync("adreste.anahtar");

        Assert.Equal(401, await StatusAsync(Me, null, [], query: $"?access_token={app.AccessToken}"));
        Assert.Equal(401, await StatusAsync("/api/live/negotiate", null, [], query: $"?negotiateVersion=1&access_token={app.AccessToken}", method: "POST"));
        app.Dispose();
    }

    /// <summary>The user and the device are both the session's; a bad token is not made good by a cookie.</summary>
    [Fact]
    public async Task With_a_token_the_cookies_of_the_request_say_nothing()
    {
        var admin = await factory.AdministratorAsync();
        var (app, deviceId) = await SignedInAsync("cerezli.anahtar");
        app.Cookies = admin.CookieHeader;

        var me = await app.GetFromJsonAsync<CurrentUserResponse>(Me);
        var device = await app.GetFromJsonAsync<CurrentDeviceResponse>("/api/devices/current");
        using var users = await app.GetAsync("/api/users");
        app.AccessToken = Unknown();
        var unknown = await app.MeAsync();

        Assert.Equal("cerezli.anahtar", me.UserName);
        Assert.Equal((deviceId, Channels.DesktopApp), (device.DeviceId, device.Kind));
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized), (users.StatusCode, unknown));

        // Another scheme in the header is nothing of ours: the browser's session counts as it always did.
        Assert.Equal(200, await StatusAsync(Me, admin.CookieHeader, ["Basic YTpi"]));
        app.Dispose();
    }

    [Fact]
    public async Task A_session_lasts_while_it_is_used_and_no_longer()
    {
        var (app, _) = await SignedInAsync("sureli.oturum");
        try
        {
            factory.Clock.Offset = TimeSpan.FromHours(6);
            var used = await app.MeAsync();
            factory.Clock.Offset = TimeSpan.FromHours(15.9);
            var slid = await app.MeAsync();
            factory.Clock.Offset = TimeSpan.FromHours(26);
            var over = await app.MeAsync();
            factory.Clock.Offset = TimeSpan.Zero;

            Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.Unauthorized), (used, slid, over));
        }
        finally
        {
            factory.Clock.Offset = TimeSpan.Zero;
            app.Dispose();
        }
    }

    /// <summary>How long a session lasts is one setting, for both ways in.</summary>
    [Fact]
    public async Task The_setting_says_how_long_a_session_lasts_the_apps_and_a_browsers()
    {
        await using var shorter = new ShortSessionApiFactory();
        var browser = await shorter.AdministratorAsync();
        var user = await TestUsers.CreateAsync(browser.Http, "kisa.oturum", []);
        var (app, _) = await DesktopDevices.SignedInAsync(shorter, browser, user.UserName);
        async Task<(HttpStatusCode App, HttpStatusCode Browser)> MeAsync()
        {
            using var me = await browser.GetAsync(Me);
            return (await app.MeAsync(), me.StatusCode);
        }

        shorter.Clock.Offset = ShortSessionApiFactory.Lifetime * 0.9;
        var within = await MeAsync();
        shorter.Clock.Offset = ShortSessionApiFactory.Lifetime * 2; // it was used in between, which counts from there
        var after = await MeAsync();

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), within);
        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized), after);
        app.Dispose();
    }

    [Fact]
    public async Task The_use_of_a_session_is_written_at_most_once_in_five_minutes()
    {
        var (app, _) = await SignedInAsync("yazilan.oturum");
        try
        {
            using var counter = new CommandCounter(factory, "IdentityModuleDbContext");
            await app.MeAsync();
            factory.Clock.Offset = TimeSpan.FromMinutes(4);
            await app.MeAsync();
            var early = Updates(counter);
            factory.Clock.Offset = TimeSpan.FromMinutes(6);
            await app.MeAsync();
            await app.MeAsync();
            factory.Clock.Offset = TimeSpan.FromMinutes(10);
            await app.MeAsync();

            Assert.Equal((0, 1), (early, Updates(counter)));
        }
        finally
        {
            factory.Clock.Offset = TimeSpan.Zero;
            app.Dispose();
        }
    }

    [Fact]
    public async Task A_use_that_cannot_be_written_does_not_fail_the_request()
    {
        var (app, _) = await SignedInAsync("yazilamayan.oturum");
        await DesktopDevices.SqlAsync(factory, "CREATE TRIGGER [identity].[TR_Test] ON [identity].[DesktopSessions] AFTER UPDATE AS THROW 50001, 'Test.', 1;");
        try
        {
            factory.Clock.Offset = TimeSpan.FromMinutes(6);

            Assert.Equal(HttpStatusCode.OK, await app.MeAsync());
            Assert.Contains(factory.Lines, l => l.Contains("was not noted", StringComparison.Ordinal));
        }
        finally
        {
            factory.Clock.Offset = TimeSpan.Zero;
            await DesktopDevices.SqlAsync(factory, "DROP TRIGGER [identity].[TR_Test];");
            app.Dispose();
        }
    }

    [Fact]
    public async Task A_sign_in_clears_away_the_sessions_that_ran_out()
    {
        var (old, _) = await SignedInAsync("eski.oturum");
        var (app, _) = await SignedInAsync("yeni.oturum");
        var user = await UserAsync("eski.oturum");
        try
        {
            factory.Clock.Offset = TimeSpan.FromHours(11);
            var before = await DesktopDevices.SessionsOfAsync(factory, user.Id);
            using var login = await app.LoginAsync("yeni.oturum", TestUsers.Password);

            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            Assert.Equal((1, 0), (before, await DesktopDevices.SessionsOfAsync(factory, user.Id)));
        }
        finally
        {
            factory.Clock.Offset = TimeSpan.Zero;
            old.Dispose();
            app.Dispose();
        }
    }

    [Fact]
    public async Task Signing_out_kills_the_token_and_no_other_session()
    {
        var (app, _) = await SignedInAsync("cikan.kisi");
        var first = app.AccessToken!;
        using var again = await app.LoginAsync("cikan.kisi", TestUsers.Password);
        var second = app.AccessToken!;
        app.AccessToken = first;

        using var logout = await app.LogoutAsync();
        var dead = await app.MeAsync();
        using var twice = await app.LogoutAsync();
        app.AccessToken = second;
        var other = await app.MeAsync();
        app.AccessToken = null;
        using var without = await app.LogoutAsync();

        Assert.NotEqual(first, second);
        Assert.Equal([204, 204, 204], new[] { logout, twice, without }.Select(r => (int)r.StatusCode));
        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.OK), (dead, other));
        Assert.Equal(1, await DesktopDevices.SessionsOfAsync(factory, (await UserAsync("cikan.kisi")).Id));
        app.Dispose();
    }

    [Fact]
    public async Task A_new_password_ends_the_session()
    {
        var admin = await factory.AdministratorAsync();
        var (app, _) = await SignedInAsync("sifresi.degisen");
        var user = await UserAsync("sifresi.degisen");

        using var reset = await admin.PostAsJsonAsync($"/api/users/{user.Id}/password", new ResetPasswordRequest("Baska-sifre-1"));

        Assert.True(reset.IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await app.MeAsync());
        app.Dispose();
    }

    /// <summary>The password was right when it was looked at and is another by the time the session is there: the old one lets nobody in.</summary>
    [Fact]
    public async Task A_password_changed_while_its_user_signs_in_leaves_a_dead_session()
    {
        var admin = await factory.AdministratorAsync();
        var (app, _) = await SignedInAsync("sifresi.yarisan");
        var user = await UserAsync("sifresi.yarisan");
        var resets = 0;
        using var counter = new CommandCounter(factory, "IdentityModuleDbContext");
        counter.Before = text =>
        {
            // The first thing written for a right password: the device was seen.
            if (text.Contains("UPDATE [identity].[RegisteredDevices]", StringComparison.Ordinal) && Interlocked.Increment(ref resets) == 1)
            {
                using var reset = Task.Run(
                    () => admin.PostAsJsonAsync($"/api/users/{user.Id}/password", new ResetPasswordRequest("Baska-sifre-1")), Ct).GetAwaiter().GetResult();
                Assert.True(reset.IsSuccessStatusCode);
            }
        };

        using var login = await app.LoginAsync(user.UserName, TestUsers.Password);

        Assert.Equal((1, HttpStatusCode.OK), (resets, login.StatusCode));
        Assert.Equal(HttpStatusCode.Unauthorized, await app.MeAsync());
        app.Dispose();
    }

    [Fact]
    public async Task A_deactivation_ends_the_session_for_good()
    {
        var admin = await factory.AdministratorAsync();
        var (app, _) = await SignedInAsync("pasif.olan");
        var user = await UserAsync("pasif.olan");

        using var passive = await admin.PutAsJsonAsync($"/api/users/{user.Id}/status", new SetUserStatusRequest(false));
        var meanwhile = await app.MeAsync();
        using var active = await admin.PutAsJsonAsync($"/api/users/{user.Id}/status", new SetUserStatusRequest(true));

        Assert.True(passive.IsSuccessStatusCode && active.IsSuccessStatusCode);
        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized), (meanwhile, await app.MeAsync()));
        app.Dispose();
    }

    /// <summary>Even if only the flag changed: the stamp is not the only thing that is looked at.</summary>
    [Fact]
    public async Task A_passive_user_is_refused_whatever_the_stamp_says()
    {
        var (app, _) = await SignedInAsync("yalniz.pasif");
        var user = await UserAsync("yalniz.pasif");

        await DesktopDevices.SqlAsync(factory, $"UPDATE [identity].[AspNetUsers] SET [IsActive] = 0 WHERE [Id] = '{user.Id}'");

        Assert.Equal(HttpStatusCode.Unauthorized, await app.MeAsync());
        app.Dispose();
    }

    [Fact]
    public async Task Revoking_the_device_ends_its_sessions_also_when_it_is_approved_again()
    {
        var admin = await factory.AdministratorAsync();
        var (app, deviceId) = await SignedInAsync("cihazi.alinan");
        var user = await UserAsync("cihazi.alinan");

        await LiveDevices.RevokeAsync(admin, deviceId);
        var revoked = await app.MeAsync();
        var rows = await DesktopDevices.SessionsOfAsync(factory, user.Id);
        await LiveDevices.ApproveAsync(admin, deviceId, Channels.DesktopApp);

        Assert.Equal((HttpStatusCode.Unauthorized, 0), (revoked, rows));
        Assert.Equal(HttpStatusCode.Unauthorized, await app.MeAsync());
        app.Dispose();
    }

    /// <summary>Between the checks of the sign-in and its session: no session may be left that the revocation did not see.</summary>
    [Fact]
    public async Task A_device_revoked_while_its_user_signs_in_gets_no_session()
    {
        var (app, deviceId) = await SignedInAsync("yarisan.iptal");
        var user = await UserAsync("yarisan.iptal");
        await DesktopDevices.SqlAsync(factory, $"DELETE FROM [identity].[DesktopSessions] WHERE [UserId] = '{user.Id}'");

        using var counter = new CommandCounter(factory, "IdentityModuleDbContext");
        counter.Before = text =>
        {
            if (text.Contains("DELETE", StringComparison.Ordinal) && text.Contains("DesktopSessions", StringComparison.Ordinal))
            {
                using var connection = new SqlConnection(factory.DatabaseConnection);
                connection.Open();
                using var revoke = new SqlCommand(
                    $"UPDATE [identity].[RegisteredDevices] SET [Status] = {(int)DeviceStatus.Revoked} WHERE [Id] = '{deviceId}'", connection);
                Assert.Equal(1, revoke.ExecuteNonQuery());
            }
        };
        using var login = await app.LoginAsync(user.UserName, TestUsers.Password);

        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        Assert.Equal(nameof(DeviceStatus.Revoked), await DesktopClient.MemberAsync(login, LoginProblem.DeviceStatus));
        Assert.Equal(0, await DesktopDevices.SessionsOfAsync(factory, user.Id));
        app.Dispose();
    }

    /// <summary>The other half: when the session is already being written, the revocation waits until it is there, and takes it away.</summary>
    [Fact]
    public async Task A_device_revoked_while_a_session_is_written_ends_it_for_good()
    {
        var admin = await factory.AdministratorAsync();
        var (app, deviceId) = await SignedInAsync("yazilirken.iptal");
        var user = await UserAsync("yazilirken.iptal");
        Task<HttpResponseMessage>? revoking = null;
        using var counter = new CommandCounter(factory, "IdentityModuleDbContext");
        counter.Before = text =>
        {
            if (revoking is null && text.Contains("INSERT INTO [identity].[DesktopSessions]", StringComparison.Ordinal))
            {
                revoking = Task.Run(() => admin.PostAsJsonAsync($"/api/devices/{deviceId}/revoke", new { }), Ct);
                var deadline = DateTime.UtcNow.AddSeconds(20);
                while (!revoking.IsCompleted && DateTime.UtcNow < deadline && Task.Run(() => DesktopDevices.HeldUpAsync(factory), Ct).GetAwaiter().GetResult() == 0)
                {
                    Thread.Sleep(20);
                }
            }
        };

        using var login = await app.LoginAsync(user.UserName, TestUsers.Password);
        using var revoked = await revoking!;
        var (meanwhile, left) = (await app.MeAsync(), await DesktopDevices.SessionsOfAsync(factory, user.Id));
        await LiveDevices.ApproveAsync(admin, deviceId, Channels.DesktopApp);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.NoContent), (login.StatusCode, revoked.StatusCode));
        Assert.Equal((HttpStatusCode.Unauthorized, 0), (meanwhile, left));
        Assert.Equal(HttpStatusCode.Unauthorized, await app.MeAsync());
        app.Dispose();
    }

    [Fact]
    public async Task The_database_holds_the_hash_and_not_the_token()
    {
        var (app, _) = await SignedInAsync("ozetli.oturum");
        var token = app.AccessToken!;
        var secret = Convert.FromBase64String(token.Replace('-', '+').Replace('_', '/') + "=");

        await using var connection = new SqlConnection(factory.DatabaseConnection);
        await connection.OpenAsync(Ct);
        await using var command = new SqlCommand("SELECT s.* FROM [identity].[DesktopSessions] s JOIN [identity].[AspNetUsers] u ON u.Id = s.UserId WHERE u.UserName = 'ozetli.oturum'", connection);
        await using var row = await command.ExecuteReaderAsync(Ct);
        Assert.True(await row.ReadAsync(Ct));

        Assert.Equal(32, secret.Length);
        Assert.Equal(SHA256.HashData(secret), (byte[])row["TokenHash"]);
        for (var i = 0; i < row.FieldCount; i++)
        {
            var bytes = row[i] as byte[] ?? Encoding.UTF8.GetBytes(row[i].ToString()!);
            Assert.False(bytes.AsSpan().IndexOf(secret) >= 0 || Encoding.UTF8.GetString(bytes).Contains(token, StringComparison.Ordinal), row.GetName(i));
        }

        Assert.False(await row.ReadAsync(Ct));
        app.Dispose();
    }

    /// <summary>A permission given for one way in is not there on the other.</summary>
    [Fact]
    public async Task A_permission_for_the_app_is_refused_to_the_browser_and_the_reverse()
    {
        var admin = await factory.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, "iki.yoldan", []);
        await LiveDevices.SetGrantsAsync(
            admin,
            user.Id,
            LiveDevices.Grant(IdentityPermissions.Login),
            LiveDevices.Grant(IdentityPermissions.UsersView, Channels.DesktopApp),
            LiveDevices.Grant(IdentityPermissions.DevicesView, Channels.Computer | Channels.Phone));
        var (app, _) = await DesktopDevices.SignedInAsync(factory, admin, user.UserName);
        using var browser = new BrowserClient(factory);
        using (var waiting = await browser.LoginAsync(user.UserName, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.Forbidden, waiting.StatusCode);
        }

        var device = (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices"))
            .Single(d => d.RequestedBy?.Id == user.Id && d.Kind == Channels.None);
        await LiveDevices.ApproveAsync(admin, device.Id, Channels.Computer);
        using (var login = await browser.LoginAsync(user.UserName, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        using var appUsers = await app.GetAsync("/api/users");
        using var appDevices = await app.GetAsync("/api/devices");
        using var browserUsers = await browser.GetAsync("/api/users");
        using var browserDevices = await browser.GetAsync("/api/devices");

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.Forbidden), (appUsers.StatusCode, appDevices.StatusCode));
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.OK), (browserUsers.StatusCode, browserDevices.StatusCode));
        app.Dispose();
    }

    /// <summary>A token of the right form that nobody was given.</summary>
    private static string Unknown() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static int Updates(CommandCounter counter) => counter.Texts.Count(t => t.Contains("UPDATE", StringComparison.Ordinal) && t.Contains("DesktopSessions", StringComparison.Ordinal));

    private async Task<(DesktopClient App, Guid DeviceId)> SignedInAsync(string userName)
    {
        var admin = await factory.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, userName, []);
        return await DesktopDevices.SignedInAsync(factory, admin, user.UserName);
    }

    private async Task<UserSummary> UserAsync(string userName) =>
        (await (await factory.AdministratorAsync()).GetFromJsonAsync<List<UserSummary>>("/api/users")).Single(u => u.UserName == userName);

    /// <summary>A request put to the server as it is, so that the header can be given twice, which a client would join into one.</summary>
    private async Task<int> StatusAsync(string path, string? cookies, string[] authorization, string? query = null, string method = "GET")
    {
        var answer = await factory.Server.SendAsync(
            http =>
            {
                (http.Request.Method, http.Request.Scheme, http.Request.Host) = (method, "https", new HostString("localhost"));
                (http.Request.Path, http.Request.QueryString) = (path, new QueryString(query));
                if (cookies is not null)
                {
                    http.Request.Headers.Cookie = cookies;
                }

                if (authorization.Length > 0)
                {
                    http.Request.Headers.Authorization = new StringValues(authorization);
                }
            },
            Ct);
        if (authorization.Any(a => a.StartsWith("Bearer", StringComparison.OrdinalIgnoreCase)))
        {
            Assert.False(answer.Response.Headers.ContainsKey("Set-Cookie"));
        }

        return answer.Response.StatusCode;
    }
}
