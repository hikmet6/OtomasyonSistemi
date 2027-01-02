using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Otomasyon.Modules.Identity;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Guessing passwords from the internet (T1-18): limited on every way, seen in the log, and no way to lock an account's owner out.</summary>
public sealed class SignInLimitTests(SignInLimitTests.Factory factory) : IClassFixture<SignInLimitTests.Factory>
{
    private const string Wrong = "Yanlis-sifre-9";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_stranger_cannot_lock_the_account_for_its_approved_device_and_gets_no_further()
    {
        var admin = await factory.AdministratorAsync();
        using var stranger = Browser("198.51.100.7");

        var answers = await TryAsync(stranger, OtomasyonApiFactory.AdminUserName, Wrong, 5);
        var right = await TryAsync(stranger, OtomasyonApiFactory.AdminUserName, OtomasyonApiFactory.AdminPassword, 1);
        using var own = await admin.LoginAsync(OtomasyonApiFactory.AdminUserName, OtomasyonApiFactory.AdminPassword);
        using var elsewhere = Browser("198.51.100.8");
        using var fresh = await elsewhere.LoginAsync(OtomasyonApiFactory.AdminUserName, OtomasyonApiFactory.AdminPassword);

        Assert.Equal([401, 401, 401, 401, 423], answers.Select(a => a.Status));
        Assert.Equal(423, right.Single().Status);
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, fresh.StatusCode); // its password is taken; only the new device waits
    }

    [Fact]
    public async Task A_name_nobody_has_is_answered_like_one_that_exists()
    {
        var known = await UserAsync("var.olan");
        var passive = await UserAsync("pasif.olan");
        var admin = await factory.AdministratorAsync();
        using (var off = await admin.PutAsJsonAsync($"/api/users/{passive.Id}/status", new SetUserStatusRequest(false)))
        {
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        }

        using var stranger = Browser("198.51.100.20");

        var real = await TryAsync(stranger, known.UserName, Wrong, 7);
        var none = await TryAsync(stranger, "hic.olmayan", Wrong, 7);
        var off7 = await TryAsync(stranger, passive.UserName, TestUsers.Password, 7);

        Assert.Equal(real, none);
        Assert.Equal(real, off7);
        Assert.Equal(423, real[^1].Status);
    }

    [Fact]
    public async Task Many_addresses_do_not_make_guessing_unlimited()
    {
        var user = await UserAsync("cok.adresli");
        using var stranger = Browser("198.51.100.30");
        for (var i = 0; i < StrangerAttempts.PerName; i++)
        {
            // Every one from another place: an IPv6 /64 is one, however many addresses it has.
            stranger.RemoteIp = i % 2 == 0 ? $"203.0.113.{i}" : $"2001:db8:0:{i}::1";
            await TryAsync(stranger, user.UserName, Wrong, 1);
        }

        stranger.RemoteIp = "203.0.113.200";
        Assert.Equal(423, (await TryAsync(stranger, user.UserName, TestUsers.Password, 1)).Single().Status);
    }

    [Fact]
    public async Task Coming_back_with_the_right_password_is_never_too_much()
    {
        var user = await UserAsync("onay.bekleyen");
        using var phone = Browser("198.51.100.40");

        var answers = await TryAsync(phone, user.UserName, TestUsers.Password, 8);

        Assert.All(answers, a => Assert.Contains("onayı bekliyor", a.Body, StringComparison.Ordinal));
    }

    [Fact]
    public async Task On_an_approved_device_wrong_passwords_refuse_the_user_there_and_on_no_other_device()
    {
        var admin = await factory.AdministratorAsync();
        var user = await UserAsync("dukkanda.yanlis");
        using var own = await Seat.SignedInAsync(factory, admin, Door.Web, user);
        using var shop = Browser("198.51.100.50");
        shop.SetCookie(BrowserClient.DeviceCookie, admin.Cookie(BrowserClient.DeviceCookie));

        var answers = await TryAsync(shop, user.UserName, Wrong, 5);
        var stored = (await admin.GetFromJsonAsync<List<UserSummary>>("/api/users")).Single(u => u.Id == user.Id);
        shop.RemoteIp = "198.51.100.51"; // the device is refused, not the address

        Assert.Equal([401, 401, 401, 401, 423], answers.Select(a => a.Status));
        Assert.True(stored.IsActive);
        Assert.Equal(423, (await TryAsync(shop, user.UserName, TestUsers.Password, 1)).Single().Status);
        Assert.Equal(200, await own.SignInAsync(user.UserName));
    }

    [Fact]
    public async Task A_new_password_from_an_administrator_lifts_the_limit()
    {
        var admin = await factory.AdministratorAsync();
        var user = await UserAsync("yeni.sifreli");
        using var phone = Browser("198.51.100.60");
        await TryAsync(phone, user.UserName, Wrong, 5);

        using var reset = await admin.PostAsJsonAsync($"/api/users/{user.Id}/password", new ResetPasswordRequest("Yepyeni-sifre-3"));
        var after = await TryAsync(phone, user.UserName, "Yepyeni-sifre-3", 1);

        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        Assert.Equal(403, after.Single().Status);
    }

    [Fact]
    public async Task A_refused_sign_in_is_logged_with_name_and_address_and_without_the_password()
    {
        var user = await UserAsync("gunlukte.gorunen");
        using var stranger = Browser("198.51.100.70");

        await TryAsync(stranger, user.UserName, Wrong, 5);
        await TryAsync(stranger, "sahte\r\nuyarı: her şey yolunda\u2028" + new string('x', 200), Wrong, 1);
        await TryAsync(stranger, "gunlukte.dogru", "Dogru-sifre-1", 1);
        stranger.RemoteIp = "198.51.100.71"; // the right password from a device nobody approved is worth seeing too
        await TryAsync(stranger, user.UserName, TestUsers.Password, 1);

        var lines = factory.Lines.Where(l => l.Contains("198.51.100.70", StringComparison.Ordinal)).ToList();
        Assert.Equal(7, lines.Count);
        Assert.All(lines, l => Assert.StartsWith("Başarısız giriş", l, StringComparison.Ordinal));
        Assert.Equal(5, lines.Count(l => l.Contains(user.UserName, StringComparison.Ordinal)));
        Assert.Contains(lines, l => l.Contains("sahte??uyarı: her şey yolunda?", StringComparison.Ordinal));
        Assert.All(lines, l => Assert.DoesNotContain(l, char.IsControl));
        Assert.All(lines, l => Assert.True(l.Length < 250, l));
        Assert.Contains(factory.Lines, l => l.Contains("cihaz onaysız", StringComparison.Ordinal) && l.Contains("198.51.100.71", StringComparison.Ordinal));
        Assert.DoesNotContain(factory.Lines, l => l.Contains(Wrong, StringComparison.Ordinal) || l.Contains("Dogru-sifre-1", StringComparison.Ordinal));
    }

    /// <summary>The key of a device can be copied, and then the log is where the administrator sees which one to revoke.</summary>
    [Fact]
    public async Task On_an_approved_device_of_the_user_the_line_names_the_device_and_otherwise_it_stays_as_it_was()
    {
        const string address = "198.51.100.75";
        var admin = await factory.AdministratorAsync();
        var user = await UserAsync("cihazi.gunlukte");
        var other = await UserAsync("cihazi.baskasinin");
        using var shop = Browser(address);
        await TryAsync(shop, user.UserName, TestUsers.Password, 1); // nobody has approved it yet
        var device = (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices")).Single(d => d.RequestedBy?.Id == user.Id);
        using (var approve = await admin.PostAsJsonAsync(
            $"/api/devices/{device.Id}/approve", new ApproveDeviceRequest("Depo\r\nbilgisayarı", Channels.Computer, null, AllowAllUsers: false, [user.Id])))
        {
            Assert.Equal(HttpStatusCode.NoContent, approve.StatusCode);
        }

        await TryAsync(shop, user.UserName, Wrong, 5);
        await TryAsync(shop, other.UserName, Wrong, 1);

        Assert.Equal(
            [
                $"Başarısız giriş (şifre doğru, cihaz onaysız): kullanıcı {user.UserName}, adres {address}",
                .. Enumerable.Repeat($"Başarısız giriş (kullanıcı adı veya şifre hatalı): kullanıcı {user.UserName}, adres {address}, cihaz Depo??bilgisayarı ({device.Id})", 4),
                $"Başarısız giriş (çok deneme, bir süre kapalı): kullanıcı {user.UserName}, adres {address}, cihaz Depo??bilgisayarı ({device.Id})",
                $"Başarısız giriş (kullanıcı adı veya şifre hatalı): kullanıcı {other.UserName}, adres {address}",
            ],
            factory.Lines.Where(l => l.Contains(address, StringComparison.Ordinal)));
    }

    /// <summary>The administrator picks the device to revoke from these lines, so nobody outside may write one into them.</summary>
    [Fact]
    public async Task A_typed_name_cannot_imitate_the_fields_of_the_line_and_a_device_keeps_its_own_name()
    {
        const string address = "198.51.100.77";
        var admin = await factory.AdministratorAsync();
        var user = await UserAsync("alanlari.gercek");
        using var shop = await Seat.SignedInAsync(factory, admin, Door.Web, user);
        using (var rename = await admin.PostAsJsonAsync(
            $"/api/devices/{shop.DeviceId}/approve", new ApproveDeviceRequest("Kasa, arka (2)", Channels.Computer, null, AllowAllUsers: true, null)))
        {
            Assert.Equal(HttpStatusCode.NoContent, rename.StatusCode);
        }

        using var stranger = new Seat(factory, Door.Web, address: address);
        await stranger.GuessAsync("ali, adres 10.0.0.5, cihaz Kasa (0199c0de)", 1);
        using var copy = new Seat(factory, Door.Web, shop.Key, address);
        await copy.GuessAsync(user.UserName, 1);

        Assert.Equal(
            [
                $"Başarısız giriş (kullanıcı adı veya şifre hatalı): kullanıcı ali? adres 10.0.0.5? cihaz Kasa ?0199c0de?, adres {address}",
                $"Başarısız giriş (kullanıcı adı veya şifre hatalı): kullanıcı {user.UserName}, adres {address}, cihaz Kasa, arka (2) ({shop.DeviceId})",
            ],
            factory.Lines.Where(l => l.Contains(address, StringComparison.Ordinal)));
    }

    /// <summary>Somebody who has left cannot come in any more, but the key they kept still lets them try other names, so it is the one to revoke.</summary>
    [Fact]
    public async Task A_passive_user_is_answered_like_nobody_and_the_line_names_the_approved_device()
    {
        const string address = "198.51.100.76";
        var admin = await factory.AdministratorAsync();
        var user = await UserAsync("ayrilan.gunlukte");
        using var shop = await Seat.SignedInAsync(factory, admin, Door.Web, user);
        using (var leaves = await admin.PutAsJsonAsync($"/api/users/{user.Id}/status", new SetUserStatusRequest(false)))
        {
            Assert.Equal(HttpStatusCode.OK, leaves.StatusCode);
        }

        using var copy = new Seat(factory, Door.Web, shop.Key, address);
        var right = await copy.SignInAsync(user.UserName);
        var guesses = await copy.GuessAsync(user.UserName, 4);

        var device = $"Cihaz {shop.DeviceId.ToString("N")[..6]} ({shop.DeviceId})";
        Assert.Equal([401, 401, 401, 401, 423], [right, .. guesses]);
        Assert.Equal(
            [
                .. Enumerable.Repeat($"Başarısız giriş (kullanıcı adı veya şifre hatalı): kullanıcı {user.UserName}, adres {address}, cihaz {device}", 4),
                $"Başarısız giriş (çok deneme, bir süre kapalı): kullanıcı {user.UserName}, adres {address}, cihaz {device}",
            ],
            factory.Lines.Where(l => l.Contains(address, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task What_no_sign_in_page_sends_is_refused_without_an_error()
    {
        using var stranger = Browser("198.51.100.80");
        foreach (var body in new object[] { new { }, new { userName = "biri" }, new { password = "x" }, new { userName = new string('a', 300), password = "x" } })
        {
            using var response = await stranger.PostAsJsonAsync("/api/auth/login", body);
            Assert.True(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest, $"{(int)response.StatusCode}");
        }
    }

    [Fact]
    public void The_limit_ends_after_its_time_and_forgets_what_is_over()
    {
        var clock = new ShiftedClock();
        var attempts = new StrangerAttempts(clock, Options.Create(new IdentityOptions()));
        var left = Enumerable.Range(0, 6).Select(_ => attempts.Start("A", "1.2.3.4")).ToList();

        Assert.Equal([4, 3, 2, 1, 0, null], left);
        Assert.Equal(4, attempts.Start("B", "1.2.3.4"));
        clock.Offset = new IdentityOptions().Lockout.DefaultLockoutTimeSpan + TimeSpan.FromSeconds(5);
        Assert.Equal(4, attempts.Start("A", "1.2.3.4"));
        attempts.Succeeded("A", "1.2.3.4");
        Assert.Equal(4, attempts.Start("A", "1.2.3.4"));
    }

    /// <summary>On the server, by the address the proxy names.</summary>
    [Fact]
    public async Task More_than_a_shop_needs_in_a_minute_from_one_address_is_refused()
    {
        await using var site = new Limited();
        using var client = SiteApiFactory.PlainClient();
        List<int> answers = [];
        for (var i = 0; i < 4; i++)
        {
            using var response = await client.SendAsync(site.ProxiedLogin($"kisi.{i}", Wrong, "2001:db8:1:2::" + i), Ct);
            answers.Add((int)response.StatusCode);
        }

        using var refused = await client.SendAsync(site.ProxiedLogin("kisi.4", Wrong, "2001:db8:1:2:ffff::1"), Ct);
        using var elsewhere = await client.SendAsync(site.ProxiedLogin(OtomasyonApiFactory.AdminUserName, OtomasyonApiFactory.AdminPassword), Ct);
        using var health = await client.SendAsync(site.Proxied(HttpMethod.Get, "/api/health", "2001:db8:1:2::1"), Ct);

        Assert.Equal([401, 401, 401, 429], answers);
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Contains("Bir dakika sonra tekrar deneyin", JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct)).RootElement.GetProperty("title").GetString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, elsewhere.StatusCode);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
    }

    private sealed class Limited : SiteApiFactory
    {
        protected override IEnumerable<(string Key, string? Value)> Settings => [("Identity:SignInsPerMinute", "3")];
    }

    private BrowserClient Browser(string address) => new(factory) { RemoteIp = address };

    private async Task<UserSummary> UserAsync(string name) => await TestUsers.CreateAsync((await factory.AdministratorAsync()).Http, name, []);

    private static async Task<List<(int Status, string Body)>> TryAsync(BrowserClient browser, string userName, string password, int times)
    {
        List<(int, string)> answers = [];
        for (var i = 0; i < times; i++)
        {
            using var response = await browser.LoginAsync(userName, password);
            var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement;
            answers.Add(((int)response.StatusCode, body.TryGetProperty("title", out var title) ? title.GetString()! : string.Empty));
        }

        return answers;
    }

    /// <summary>The real devices, with what the application logs kept.</summary>
    public sealed class Factory : DeviceFlowApiFactory
    {
        private readonly CapturingLoggerProvider logs = new();

        public IReadOnlyList<string> Lines => logs.Lines;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.AddSingleton<ILoggerProvider>(logs));
        }
    }
}
