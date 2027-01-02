using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The desktop app's own door (ADR 0034): the same rules, refusals, counters and log lines as the web's, a device of its own kind, and
/// tokens in the answer in place of cookies.
/// </summary>
public sealed class DesktopSignInTests(DesktopApiFactory factory) : IClassFixture<DesktopApiFactory>
{
    private const string Wrong = "Yanlis-sifre-9";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_app_signing_in_for_the_first_time_waits_for_approval_and_is_known_again_by_its_device_token()
    {
        var admin = await factory.AdministratorAsync();
        await UserAsync("uygulama.yeni");
        using var app = new DesktopClient(factory);

        using var first = await app.LoginAsync("uygulama.yeni", TestUsers.Password);
        var given = app.DeviceToken;
        using var second = await app.LoginAsync("uygulama.yeni", TestUsers.Password);
        var device = await DesktopDevices.OfAsync(admin, "uygulama.yeni");

        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (first.StatusCode, second.StatusCode));
        Assert.Equal(nameof(DeviceStatus.Pending), await DesktopClient.MemberAsync(first, LoginProblem.DeviceStatus));
        Assert.Contains("onayı bekliyor", await DesktopClient.MemberAsync(first, "title"), StringComparison.Ordinal);
        Assert.NotNull(given);
        Assert.Null(app.AccessToken);
        Assert.True(first.Headers.CacheControl?.NoStore);
        Assert.Equal((DeviceStatus.Pending, Channels.DesktopApp, DesktopClient.Agent), (device.Status, device.Kind, device.UserAgent));
        Assert.DoesNotContain(device.Id.ToString("N"), given, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task On_its_approved_device_the_app_gets_a_session_with_the_permissions_of_its_channel()
    {
        var admin = await factory.AdministratorAsync();
        var user = await UserAsync("uygulama.onayli", LiveDevices.Grant(IdentityPermissions.UsersView, Channels.DesktopApp), LiveDevices.Grant(IdentityPermissions.DevicesView, Channels.Computer));
        var (app, deviceId) = await DesktopDevices.WaitingAsync(factory, admin, user.UserName);
        await LiveDevices.ApproveAsync(admin, deviceId, Channels.DesktopApp);

        using var login = await app.LoginAsync(user.UserName, TestUsers.Password);
        var answer = (await login.Content.ReadFromJsonAsync<DesktopLoginResponse>(Ct))!;
        var me = await app.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me");
        var current = await app.GetFromJsonAsync<CurrentDeviceResponse>("/api/devices/current");

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.True(login.Headers.CacheControl?.NoStore);
        Assert.Equal(43, answer.AccessToken.Length);
        Assert.Equal((user.Id, user.UserName), (answer.User.Id, answer.User.UserName));
        Assert.Equal([IdentityPermissions.UsersView, IdentityPermissions.Login], me.Permissions);
        Assert.Equal(answer.User.Permissions, me.Permissions);
        Assert.Equal((deviceId, Channels.DesktopApp), (current.DeviceId, current.Kind));
        app.Dispose();
    }

    [Fact]
    public async Task On_a_revoked_device_the_app_is_refused_and_still_known()
    {
        var admin = await factory.AdministratorAsync();
        await UserAsync("uygulama.iptal");
        var (app, deviceId) = await DesktopDevices.SignedInAsync(factory, admin, "uygulama.iptal");
        await LiveDevices.RevokeAsync(admin, deviceId);

        using var login = await app.LoginAsync("uygulama.iptal", TestUsers.Password);
        var tokenAfter = await DesktopClient.MemberAsync(login, LoginProblem.DeviceToken);
        await LiveDevices.ApproveAsync(admin, deviceId, Channels.DesktopApp);
        using var again = await app.LoginAsync("uygulama.iptal", TestUsers.Password);

        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        Assert.Equal(nameof(DeviceStatus.Revoked), await DesktopClient.MemberAsync(login, LoginProblem.DeviceStatus));
        Assert.NotNull(tokenAfter);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        app.Dispose();
    }

    [Fact]
    public async Task A_device_open_to_others_or_a_user_without_the_login_permission_for_the_app_gets_no_session()
    {
        var admin = await factory.AdministratorAsync();
        var owner = await UserAsync("uygulama.sahibi");
        await UserAsync("uygulama.baskasi");
        var noLogin = await BareUserAsync("uygulama.girissiz", LiveDevices.Grant(IdentityPermissions.Login, Channels.Phone | Channels.Computer));
        var (limited, _) = await DesktopDevices.SignedInAsync(factory, admin, owner.UserName, [owner.Id]);
        var (open, openId) = await DesktopDevices.WaitingAsync(factory, admin, noLogin.UserName);
        await LiveDevices.ApproveAsync(admin, openId, Channels.DesktopApp);

        using var other = await limited.LoginAsync("uygulama.baskasi", TestUsers.Password);
        using var without = await open.LoginAsync(noLogin.UserName, TestUsers.Password);

        foreach (var refused in new[] { other, without })
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal("Bu cihazdan giriş yetkiniz yok. Yöneticinize başvurun.", await DesktopClient.MemberAsync(refused, "title"));
            Assert.Null(await DesktopClient.MemberAsync(refused, LoginProblem.DeviceStatus));
        }

        Assert.Equal(0, await DesktopDevices.SessionsOfAsync(factory, noLogin.Id));
        limited.Dispose();
        open.Dispose();
    }

    [Fact]
    public async Task On_an_approved_app_wrong_passwords_refuse_the_user_there_and_on_no_other_device()
    {
        var admin = await factory.AdministratorAsync();
        var user = await UserAsync("uygulamada.yanlis");
        var (app, _) = await DesktopDevices.SignedInAsync(factory, admin, user.UserName);
        var (browser, _) = await LiveDevicesOfAsync(admin, user.UserName);

        var answers = await TryAsync(app, user.UserName, Wrong, 5);
        using var right = await app.LoginAsync(user.UserName, TestUsers.Password);
        using var elsewhere = await browser.LoginAsync(user.UserName, TestUsers.Password);

        Assert.Equal([401, 401, 401, 401, 423], answers);
        Assert.Equal(HttpStatusCode.Locked, right.StatusCode);
        Assert.Equal(HttpStatusCode.OK, elsewhere.StatusCode);
        app.Dispose();
        browser.Dispose();
    }

    /// <summary>One count for both doors, or the second would double the guesses; and the owner's own app does not feel them.</summary>
    [Fact]
    public async Task A_strangers_guesses_at_both_doors_count_together_and_lock_nobody_out()
    {
        var admin = await factory.AdministratorAsync();
        var user = await UserAsync("uygulamada.yabanci");
        var (own, _) = await DesktopDevices.SignedInAsync(factory, admin, user.UserName);
        using var browser = new BrowserClient(factory) { RemoteIp = "198.51.100.90" };
        using var app = new DesktopClient(factory) { RemoteIp = "198.51.100.90" };

        List<int> answers = [];
        for (var i = 0; i < 3; i++)
        {
            using var guess = await browser.LoginAsync(user.UserName, Wrong);
            answers.Add((int)guess.StatusCode);
        }

        answers.AddRange(await TryAsync(app, user.UserName, Wrong, 2));
        using var late = await browser.LoginAsync(user.UserName, TestUsers.Password);
        using var mine = await own.LoginAsync(user.UserName, TestUsers.Password);

        Assert.Equal([401, 401, 401, 401, 423], answers);
        Assert.Equal(HttpStatusCode.Locked, late.StatusCode);
        Assert.Equal(HttpStatusCode.OK, mine.StatusCode);
        own.Dispose();
    }

    [Fact]
    public async Task A_name_nobody_has_is_answered_like_one_that_exists()
    {
        await UserAsync("uygulamada.var");
        using var app = new DesktopClient(factory) { RemoteIp = "198.51.100.91" };

        Assert.Equal(await TryAsync(app, "uygulamada.var", Wrong, 6), await TryAsync(app, "uygulamada.yok", Wrong, 6));
    }

    [Fact]
    public async Task What_no_app_sends_is_refused_without_an_error()
    {
        using var app = new DesktopClient(factory) { RemoteIp = "198.51.100.92" };
        object[] bodies =
        [
            new { }, new { userName = "biri" }, new { password = "x" }, new { userName = new string('a', 300), password = "x" },
            new { userName = "biri", password = "x", deviceToken = "bozuk" }, new { userName = "biri", password = "x", deviceToken = new string('C', 200_000) },
        ];

        foreach (var body in bodies)
        {
            using var response = await app.PostAsJsonAsync(DesktopClient.LoginPath, body);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    [Fact]
    public async Task Somebody_bound_to_the_work_network_gets_in_only_from_there_and_leaves_no_device_outside()
    {
        var admin = await factory.AdministratorAsync();
        using (var branch = await admin.PostAsJsonAsync("/api/branches", new CreateBranchRequest("AGUYG1", "Ağ Uygulama", BranchType.Store, ["192.168.61.0/24"])))
        {
            Assert.Equal(HttpStatusCode.Created, branch.StatusCode);
        }

        var user = await TestUsers.CreateAsync(admin.Http, "uygulama.agdan", [], workNetworkOnly: true);
        using var outside = new DesktopClient(factory) { RemoteIp = "85.99.1.2" };

        using var refused = await outside.LoginAsync(user.UserName, TestUsers.Password);
        var devices = await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices");
        using var inside = new DesktopClient(factory) { RemoteIp = "192.168.61.7" };
        using var waiting = await inside.LoginAsync(user.UserName, TestUsers.Password);

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains("işyeri ağından", await DesktopClient.MemberAsync(refused, "title"), StringComparison.Ordinal);
        Assert.Null(outside.DeviceToken);
        Assert.DoesNotContain(devices, d => d.RequestedBy?.Id == user.Id);
        Assert.Equal(nameof(DeviceStatus.Pending), await DesktopClient.MemberAsync(waiting, LoginProblem.DeviceStatus));
    }

    /// <summary>Both doors take from one allowance, or a guesser would have two.</summary>
    [Fact]
    public async Task The_sign_ins_of_an_address_are_limited_over_both_doors_together()
    {
        await using var limited = new Limited();
        using var browser = new BrowserClient(limited) { RemoteIp = "198.51.100.93" };
        using var app = new DesktopClient(limited) { RemoteIp = "198.51.100.93" };
        using var elsewhere = new DesktopClient(limited) { RemoteIp = "198.51.100.94" };

        List<int> answers = [];
        for (var i = 0; i < 2; i++)
        {
            using var guess = await browser.LoginAsync($"kisi.{i}", Wrong);
            answers.Add((int)guess.StatusCode);
        }

        answers.AddRange(await TryAsync(app, "kisi.9", Wrong, 2));
        answers.AddRange(await TryAsync(elsewhere, "kisi.9", Wrong, 1));

        Assert.Equal([401, 401, 401, 429, 401], answers);
    }

    [Fact]
    public async Task With_no_device_approved_the_administrators_app_is_the_first_one_and_a_browser_then_waits()
    {
        await using var fresh = new DeviceFlowApiFactory();
        using var app = new DesktopClient(fresh);
        using var browser = new BrowserClient(fresh);

        using var login = await app.LoginAsync(OtomasyonApiFactory.AdminUserName, OtomasyonApiFactory.AdminPassword);
        var device = Assert.Single(await app.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices"));
        using var waits = await browser.LoginAsync(OtomasyonApiFactory.AdminUserName, OtomasyonApiFactory.AdminPassword);

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal(
            (DeviceStatus.Approved, Channels.DesktopApp, "İlk yönetici cihazı", true), (device.Status, device.Kind, device.Name, device.AllowAllUsers));
        Assert.Equal(nameof(DeviceStatus.Pending), await DesktopClient.MemberAsync(waits, LoginProblem.DeviceStatus));
    }

    /// <summary>What names a browser's device is nothing at the app's door, and the other way round.</summary>
    [Fact]
    public async Task A_device_cookie_is_no_device_token_and_a_device_token_no_device_cookie()
    {
        var admin = await factory.AdministratorAsync();
        var user = await UserAsync("karisik.cihaz");
        var (app, appDevice) = await DesktopDevices.SignedInAsync(factory, admin, user.UserName);
        var (browser, browserDevice) = await LiveDevicesOfAsync(admin, user.UserName);
        using var falseApp = new DesktopClient(factory) { DeviceToken = browser.Cookie(BrowserClient.DeviceCookie) };
        using var falseBrowser = new BrowserClient(factory);
        falseBrowser.SetCookie(BrowserClient.DeviceCookie, app.DeviceToken);

        using var asApp = await falseApp.LoginAsync(user.UserName, TestUsers.Password);
        using var asBrowser = await falseBrowser.LoginAsync(user.UserName, TestUsers.Password);
        browser.SetCookie(BrowserClient.DeviceCookie, app.DeviceToken);
        using var session = await browser.GetAsync("/api/auth/me");
        var devices = (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices")).Where(d => d.RequestedBy?.Id == user.Id).ToList();

        Assert.Equal(nameof(DeviceStatus.Pending), await DesktopClient.MemberAsync(asApp, LoginProblem.DeviceStatus));
        Assert.Equal(nameof(DeviceStatus.Pending), await DesktopClient.MemberAsync(asBrowser, LoginProblem.DeviceStatus));
        Assert.Equal(HttpStatusCode.Forbidden, session.StatusCode);
        Assert.Equal(
            new[] { Channels.None, Channels.DesktopApp }.Order(), devices.Where(d => d.Id != appDevice && d.Id != browserDevice).Select(d => d.Kind).Order());
        app.Dispose();
        browser.Dispose();
    }

    /// <summary>A stolen session must not be a way to the token of its device, which lasts much longer.</summary>
    [Fact]
    public async Task A_session_at_the_sign_in_does_not_name_the_device()
    {
        var admin = await factory.AdministratorAsync();
        var user = await UserAsync("oturumla.giren");
        var (app, _) = await DesktopDevices.SignedInAsync(factory, admin, user.UserName);

        using var login = await app.PostAsJsonAsync(DesktopClient.LoginPath, new DesktopLoginRequest(user.UserName, TestUsers.Password, null));

        Assert.Equal(nameof(DeviceStatus.Pending), await DesktopClient.MemberAsync(login, LoginProblem.DeviceStatus));
        app.Dispose();
    }

    [Fact]
    public async Task Cookies_at_the_apps_door_say_nothing_and_are_not_renewed()
    {
        var admin = await factory.AdministratorAsync();
        var user = await UserAsync("cerezle.gelen");
        using var app = new DesktopClient(factory) { Cookies = admin.CookieHeader };

        using var login = await app.LoginAsync(user.UserName, TestUsers.Password);
        using var logout = await app.LogoutAsync();
        using var still = await admin.GetAsync("/api/auth/me");

        Assert.Equal(nameof(DeviceStatus.Pending), await DesktopClient.MemberAsync(login, LoginProblem.DeviceStatus)); // not the browser's approved device
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.OK, still.StatusCode);
    }

    /// <summary>It would answer with cookies, and with a sign-out that closes nothing.</summary>
    [Fact]
    public async Task The_browsers_door_sends_the_app_to_its_own()
    {
        var admin = await factory.AdministratorAsync();
        var user = await UserAsync("yanlis.kapida");
        var (app, _) = await DesktopDevices.SignedInAsync(factory, admin, user.UserName);

        using var login = await app.PostAsJsonAsync("/api/auth/login", new LoginRequest(user.UserName, TestUsers.Password));
        using var logout = await app.PostAsJsonAsync("/api/auth/logout", new { });

        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (login.StatusCode, logout.StatusCode));
        Assert.Equal(HttpStatusCode.OK, await app.MeAsync());
        app.Dispose();
    }

    [Fact]
    public async Task A_refused_sign_in_is_logged_like_the_webs_and_no_secret_is_ever()
    {
        var admin = await factory.AdministratorAsync();
        var user = await UserAsync("uygulama.gunluk");
        using var app = new DesktopClient(factory) { RemoteIp = "198.51.100.95" };
        await TryAsync(app, user.UserName, Wrong, 1);
        using (var waiting = await app.LoginAsync(user.UserName, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.Forbidden, waiting.StatusCode);
        }

        var first = app.DeviceToken!;
        await LiveDevices.ApproveAsync(admin, (await DesktopDevices.OfAsync(admin, user.UserName)).Id, Channels.DesktopApp);
        using (var login = await app.LoginAsync(user.UserName, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        var token = app.AccessToken!;
        Assert.Equal(HttpStatusCode.OK, await app.MeAsync());
        using (var logout = await app.LogoutAsync())
        {
            Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await app.MeAsync());

        var lines = factory.Lines;
        Assert.Equal(
            [
                $"Başarısız giriş (kullanıcı adı veya şifre hatalı): kullanıcı {user.UserName}, adres 198.51.100.95",
                $"Başarısız giriş (şifre doğru, cihaz onaysız): kullanıcı {user.UserName}, adres 198.51.100.95",
            ],
            lines.Where(l => l.Contains("198.51.100.95", StringComparison.Ordinal)));
        foreach (var secret in new[] { Wrong, TestUsers.Password, first, app.DeviceToken!, token })
        {
            Assert.DoesNotContain(lines, l => l.Contains(secret, StringComparison.Ordinal));
        }

        // Nor a line for each request turned away, which anybody could fill the log with.
        Assert.DoesNotContain(lines, l => l.Contains("Otomasyon.DesktopSession", StringComparison.Ordinal));
    }

    /// <summary>Also when the password was right, but came from outside the work network.</summary>
    [Fact]
    public async Task On_an_approved_app_the_line_names_the_device()
    {
        const string outside = "85.99.1.3";
        var admin = await factory.AdministratorAsync();
        using (var branch = await admin.PostAsJsonAsync("/api/branches", new CreateBranchRequest("AGUYG2", "Ağ Uygulama 2", BranchType.Store, ["192.168.62.0/24"])))
        {
            Assert.Equal(HttpStatusCode.Created, branch.StatusCode);
        }

        var user = await TestUsers.CreateAsync(admin.Http, "uygulama.cihazli", [], workNetworkOnly: true);
        using var app = new DesktopClient(factory) { RemoteIp = "192.168.62.7" };
        using (var waiting = await app.LoginAsync(user.UserName, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.Forbidden, waiting.StatusCode);
        }

        await LiveDevices.ApproveAsync(admin, (await DesktopDevices.OfAsync(admin, user.UserName)).Id, Channels.DesktopApp);
        var approved = await DesktopDevices.OfAsync(admin, user.UserName);
        var device = $"{approved.Name} ({approved.Id})";
        app.RemoteIp = outside;

        Assert.Equal([401], await TryAsync(app, user.UserName, Wrong, 1));
        Assert.Equal([403], await TryAsync(app, user.UserName, TestUsers.Password, 1));

        Assert.Equal(
            [
                $"Başarısız giriş (kullanıcı adı veya şifre hatalı): kullanıcı {user.UserName}, adres {outside}, cihaz {device}",
                $"Başarısız giriş (şifre doğru, işyeri ağı dışından): kullanıcı {user.UserName}, adres {outside}, cihaz {device}",
            ],
            factory.Lines.Where(l => l.Contains(outside, StringComparison.Ordinal)));
    }

    private sealed class Limited : DeviceFlowApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("Identity:SignInsPerMinute", "3");
        }
    }

    private async Task<UserSummary> UserAsync(string name, params UserPermissionGrant[] grants) =>
        await BareUserAsync(name, [LiveDevices.Grant(IdentityPermissions.Login), .. grants]);

    private async Task<UserSummary> BareUserAsync(string name, params UserPermissionGrant[] grants)
    {
        var admin = await factory.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, name, []);
        await LiveDevices.SetGrantsAsync(admin, user.Id, grants);
        return user;
    }

    /// <summary>A browser signed in on its own approved computer.</summary>
    private async Task<(BrowserClient Browser, Guid DeviceId)> LiveDevicesOfAsync(BrowserClient admin, string userName)
    {
        var browser = new BrowserClient(factory);
        using var waiting = await browser.LoginAsync(userName, TestUsers.Password);
        var device = Assert.Single(
            await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices"),
            d => d.Status == DeviceStatus.Pending && d.Kind == Channels.None && d.RequestedBy?.UserName == userName);
        await LiveDevices.ApproveAsync(admin, device.Id, Channels.Computer);
        using var login = await browser.LoginAsync(userName, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (browser, device.Id);
    }

    private static async Task<List<int>> TryAsync(DesktopClient app, string userName, string password, int times)
    {
        List<int> answers = [];
        for (var i = 0; i < times; i++)
        {
            using var response = await app.LoginAsync(userName, password);
            answers.Add((int)response.StatusCode);
        }

        return answers;
    }
}
