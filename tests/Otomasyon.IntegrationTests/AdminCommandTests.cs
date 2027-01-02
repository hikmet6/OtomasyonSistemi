using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Otomasyon.Api.Admin;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The command on the server for when nobody can sign in (T1-18), beside a running application on the same database, as it is used.
/// </summary>
public sealed class AdminCommandTests(DeviceFlowApiFactory factory) : IClassFixture<DeviceFlowApiFactory>
{
    private const string NewPassword = "Yepyeni-sifre-9";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_waiting_device_of_an_administrator_is_approved_for_that_administrator_alone()
    {
        var admin = await factory.AdministratorAsync();
        var second = await AdministratorNamedAsync("cihaz.bekleyen");
        using var lost = new BrowserClient(factory);
        using (var waiting = await lost.LoginAsync(second.UserName, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.Forbidden, waiting.StatusCode);
        }

        var device = (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices")).Single(d => d.RequestedBy?.Id == second.Id);
        var listed = await RunAsync("status");
        var approved = await RunAsync("approve-device", device.Id.ToString(), "--kind", "phone");

        Assert.Contains(device.Id.ToString(), listed.Out, StringComparison.Ordinal);
        Assert.Contains("onay bekliyor", listed.Out, StringComparison.Ordinal);
        Assert.Equal(0, approved.Code);
        using var login = await lost.LoginAsync(second.UserName, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var after = (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices")).Single(d => d.Id == device.Id);
        Assert.Equal((DeviceStatus.Approved, Channels.Phone, false), (after.Status, after.Kind, after.AllowAllUsers));
        Assert.Equal([second.Id], after.AllowedUsers.Select(u => u.Id));
        Assert.NotNull(after.UpdatedAt);
        Assert.Single(approved.Journal);
        Assert.Contains(device.Id.ToString(), approved.Journal[0], StringComparison.Ordinal);

        var again = await RunAsync("approve-device", device.Id.ToString(), "--kind", "desktop");
        Assert.Equal(1, again.Code);
        Assert.Empty(again.Journal);
    }

    [Fact]
    public async Task A_device_of_somebody_else_is_left_to_the_application()
    {
        var admin = await factory.AdministratorAsync();
        var seller = await TestUsers.CreateAsync(admin.Http, "cihazli.satis", []);
        using var phone = new BrowserClient(factory);
        using var waiting = await phone.LoginAsync(seller.UserName, TestUsers.Password);
        var device = (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices")).Single(d => d.RequestedBy?.Id == seller.Id);

        var refused = await RunAsync("approve-device", device.Id.ToString(), "--kind", "phone");

        Assert.Equal(1, refused.Code);
        Assert.Contains("Yönetici", refused.Error, StringComparison.Ordinal);
        Assert.Equal(DeviceStatus.Pending, (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices")).Single(d => d.Id == device.Id).Status);
    }

    /// <summary>The desktop app's device has its own kind, which the command names and nobody has to guess.</summary>
    [Fact]
    public async Task A_waiting_desktop_app_is_approved_as_that_and_as_nothing_else()
    {
        var admin = await factory.AdministratorAsync();
        var second = await AdministratorNamedAsync("uygulamasi.bekleyen");
        var (app, deviceId) = await DesktopDevices.WaitingAsync(factory, admin, second.UserName);

        var listed = await RunAsync("status");
        var asComputer = await RunAsync("approve-device", deviceId.ToString(), "--kind", "desktop");
        var asPhone = await RunAsync("approve-device", deviceId.ToString(), "--kind", "phone");
        var approved = await RunAsync("approve-device", deviceId.ToString(), "--kind", "app");
        var after = await RunAsync("status");

        Assert.Contains("onay bekliyor, masaüstü uygulaması, giriş yapan: uygulamasi.bekleyen", listed.Out, StringComparison.Ordinal);
        foreach (var refused in new[] { asComputer, asPhone })
        {
            Assert.Equal(1, refused.Code);
            Assert.Contains("--kind app", refused.Error, StringComparison.Ordinal);
            Assert.Empty(refused.Journal);
        }

        Assert.Equal(0, approved.Code);
        Assert.Contains("masaüstü uygulaması olarak", approved.Out, StringComparison.Ordinal);
        Assert.Contains(", masaüstü uygulaması, yalnız: uygulamasi.bekleyen", after.Out, StringComparison.Ordinal);
        using var login = await app.LoginAsync(second.UserName, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        app.Dispose();
    }

    [Fact]
    public async Task A_waiting_browser_is_not_approved_as_the_desktop_app()
    {
        var admin = await factory.AdministratorAsync();
        var second = await AdministratorNamedAsync("tarayicisi.bekleyen");
        using var browser = new BrowserClient(factory);
        using var waiting = await browser.LoginAsync(second.UserName, TestUsers.Password);
        var device = await DeviceOfAsync(second.Id);

        var refused = await RunAsync("approve-device", device.Id.ToString(), "--kind", "app");

        Assert.Equal(1, refused.Code);
        Assert.Contains("--kind phone ya da --kind desktop", refused.Error, StringComparison.Ordinal);
        Assert.Equal((DeviceStatus.Pending, Channels.None), ((await DeviceOfAsync(second.Id)).Status, (await DeviceOfAsync(second.Id)).Kind));
    }

    /// <summary>Lost keys: a salesperson tried the shop computer first, then the administrator on the same browser.</summary>
    [Fact]
    public async Task On_a_browser_somebody_else_used_first_the_administrator_gets_in()
    {
        var admin = await factory.AdministratorAsync();
        var seller = await TestUsers.CreateAsync(admin.Http, "once.gelen.satis", []);
        var second = await AdministratorNamedAsync("sonra.gelen.yonetici");
        using var shop = new BrowserClient(factory);
        using var first = await shop.LoginAsync(seller.UserName, TestUsers.Password);
        var device = await DeviceOfAsync(seller.Id);
        var before = await RunAsync("approve-device", device.Id.ToString(), "--kind", "desktop");
        using var waiting = await shop.LoginAsync(second.UserName, TestUsers.Password);
        using var sellerAgain = await shop.LoginAsync(seller.UserName, TestUsers.Password);

        var status = await RunAsync("status");
        var approved = await RunAsync("approve-device", device.Id.ToString(), "--kind", "desktop");

        Assert.Equal(1, before.Code);
        Assert.Contains("aynı tarayıcıda", before.Error, StringComparison.Ordinal);
        Assert.Contains($"giriş yapan: {second.UserName}", status.Out, StringComparison.Ordinal);
        Assert.Equal(0, approved.Code);
        using var login = await shop.LoginAsync(second.UserName, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        // It is that administrator's alone: who came first gets nothing from it.
        using var other = await shop.LoginAsync(seller.UserName, TestUsers.Password);
        Assert.Equal(HttpStatusCode.Forbidden, other.StatusCode);
        Assert.Equal([second.Id], (await DeviceOfAsync(second.Id)).AllowedUsers.Select(u => u.Id));
    }

    [Fact]
    public async Task Nobody_takes_over_a_device_that_no_longer_waits_and_the_command_says_how_to_go_on()
    {
        var admin = await factory.AdministratorAsync();
        var seller = await TestUsers.CreateAsync(admin.Http, "onayli.satis", []);
        var second = await AdministratorNamedAsync("yabanci.cihazda");
        using var phone = new BrowserClient(factory);
        using var first = await phone.LoginAsync(seller.UserName, TestUsers.Password);
        var device = await DeviceOfAsync(seller.Id);
        using (var approve = await admin.PostAsJsonAsync(
                   $"/api/devices/{device.Id}/approve", new ApproveDeviceRequest("Satış telefonu", Channels.Phone, null, AllowAllUsers: false, [seller.Id])))
        {
            Assert.Equal(HttpStatusCode.NoContent, approve.StatusCode);
        }

        using var stranger = await phone.LoginAsync(second.UserName, TestUsers.Password);
        var open = await RunAsync("approve-device", device.Id.ToString(), "--kind", "phone");
        using (var revoke = await admin.PostAsJsonAsync($"/api/devices/{device.Id}/revoke", new { }))
        {
            Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        }

        var revoked = await RunAsync("approve-device", device.Id.ToString(), "--kind", "phone");

        Assert.Equal(seller.Id, (await DeviceOfAsync(seller.Id)).RequestedBy?.Id);
        Assert.Equal((1, 1), (open.Code, revoked.Code));
        Assert.All([open, revoked], r => Assert.Contains("gizli pencere", r.Error, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_restriction_to_the_work_network_is_lifted()
    {
        var user = await AdministratorNamedAsync("agda.kalan", workNetworkOnly: true);

        var status = await RunAsync("status");
        var cleared = await RunAsync("clear-work-network", user.UserName);
        var again = await RunAsync("clear-work-network", user.UserName);

        Assert.Contains("yalnız işyeri ağından", status.Out, StringComparison.Ordinal);
        Assert.Equal(0, cleared.Code);
        var after = await UserAsync(user.Id);
        Assert.False(after.WorkNetworkOnly);
        Assert.NotNull(after.UpdatedAt);
        Assert.Null(after.UpdatedBy);
        Assert.Single(cleared.Journal);
        Assert.Equal(0, again.Code);
        Assert.Empty(again.Journal);
    }

    [Fact]
    public async Task A_passive_and_locked_administrator_can_sign_in_again()
    {
        var admin = await factory.AdministratorAsync();
        var user = await AdministratorNamedAsync("pasif.olan");
        using var browser = new BrowserClient(factory);
        browser.SetCookie(BrowserClient.DeviceCookie, admin.Cookie(BrowserClient.DeviceCookie)); // the command sees and lifts the refusals of approved devices only
        for (var i = 0; i < 5; i++)
        {
            using var wrong = await browser.LoginAsync(user.UserName, "Yanlis-sifre-1");
        }

        using (var locked = await browser.LoginAsync(user.UserName, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.Locked, locked.StatusCode);
        }

        Assert.Contains("kilitli", (await RunAsync("status")).Out, StringComparison.Ordinal);
        using (var passive = await admin.PutAsJsonAsync($"/api/users/{user.Id}/status", new SetUserStatusRequest(false)))
        {
            Assert.Equal(HttpStatusCode.OK, passive.StatusCode);
        }

        var activated = await RunAsync("activate", user.UserName);

        Assert.Equal(0, activated.Code);
        Assert.Single(activated.Journal);
        using var login = await browser.LoginAsync(user.UserName, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    /// <summary>A copied key has the administrator refused on its device alone; whoever stands at the server sees which one that is.</summary>
    [Fact]
    public async Task Status_names_the_device_an_administrator_is_refused_on_and_until_when()
    {
        var admin = await factory.AdministratorAsync();
        var user = await AdministratorNamedAsync("bir.cihazda.kilitli");
        using var copied = await Seat.SignedInAsync(factory, admin, Door.Web, user);
        using var own = await Seat.SignedInAsync(factory, admin, Door.App, user);
        await copied.GuessAsync(user.UserName, 4);
        await own.GuessAsync(user.UserName, 4);
        var before = await LinesOfAsync(user);
        var earliest = DateTimeOffset.UtcNow.AddMinutes(15);
        await copied.GuessAsync(user.UserName, 1);
        var latest = DateTimeOffset.UtcNow.AddMinutes(15);

        var refused = await LinesOfAsync(user);
        using (var revoke = await admin.PostAsJsonAsync($"/api/devices/{copied.DeviceId}/revoke", new { }))
        {
            Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        }

        var revoked = await LinesOfAsync(user);

        var person = $"  {user.UserName} ({user.FullName}): aktif";
        Assert.Equal([person], before);
        Assert.Equal(2, refused.Count);
        Assert.Equal(person, refused[0]);
        Assert.Contains(refused[1], new[] { earliest, latest }.Select(until => RefusedLine(until, NameOf(copied))));
        Assert.Equal([person], revoked); // it is closed to everybody now, with the right password too
    }

    /// <summary>On a device that is open to others only, no password of the administrator helps, so a time at which it would is not true.</summary>
    [Fact]
    public async Task Status_names_no_device_that_is_closed_to_the_administrator_and_counts_its_wrong_ones_all_the_same()
    {
        var admin = await factory.AdministratorAsync();
        var (user, other) = (await AdministratorNamedAsync("cihazi.kapanan"), await AdministratorNamedAsync("cihazi.alan"));
        var seats = await Seat.SignedInAsync(factory, admin, user, 5);
        await seats[0].GuessAsync(user.UserName, 5);
        var open = await LinesOfAsync(user);
        await CloseAsync(seats[0], Closing.OpenToOthers, other);
        var limited = await LinesOfAsync(user);

        foreach (var seat in seats.Skip(1).Take(3))
        {
            await seat.GuessAsync(user.UserName, 5);
        }

        await CloseAsync(seats[1], Closing.Revoked, other);
        var all = await LinesOfAsync(user);

        Assert.EndsWith(NameOf(seats[0]), Assert.Single(open.Skip(1)), StringComparison.Ordinal);
        Assert.Single(limited);
        Assert.Equal(["bütün onaylı cihazlarda", NameOf(seats[2]), NameOf(seats[3])], all.Skip(1).Select(l => l.Split("saatine kadar): ")[1]));
        Assert.Equal(423, await seats[4].SignInAsync(user.UserName));
        seats.ForEach(s => s.Dispose());
    }

    /// <summary>The worst case: so many copied keys that every approved device of the administrator refuses.</summary>
    [Theory]
    [InlineData("activate")]
    [InlineData("reset-password")]
    public async Task What_lifts_a_refusal_lifts_it_on_every_device(string command)
    {
        var password = command == "activate" ? TestUsers.Password : NewPassword;
        var admin = await factory.AdministratorAsync();
        var user = await AdministratorNamedAsync($"her.cihazda.{command}");
        var seats = await Seat.SignedInAsync(factory, admin, user, 5);
        foreach (var seat in seats.Take(4))
        {
            await seat.GuessAsync(user.UserName, 5);
        }

        var refused = await seats[4].SignInAsync(user.UserName);
        var first = DateTimeOffset.UtcNow.AddMinutes(-10); // on the first device, and on each further one a minute later
        for (var i = 0; i < 4; i++)
        {
            await DesktopDevices.SqlAsync(
                factory,
                $"UPDATE [identity].[WrongPasswordCounts] SET [LastAt] = '{first.AddMinutes(i):O}' WHERE [UserId] = '{user.Id}' AND [DeviceId] = '{seats[i].DeviceId}'");
        }

        var before = await LinesOfAsync(user);
        var lifted = await RunAsync([NewPassword, NewPassword], command, user.UserName);
        var after = await LinesOfAsync(user);

        var person = $"  {user.UserName} ({user.FullName}): aktif";
        Assert.Equal(423, refused);
        Assert.Equal(
            [
                person,
                RefusedLine(first.AddMinutes(15), "bütün onaylı cihazlarda"),
                .. seats.Take(4).Select((seat, i) => RefusedLine(first.AddMinutes(15 + i), NameOf(seat))),
            ],
            before);
        Assert.Equal((0, 1), (lifted.Code, lifted.Journal.Count));
        Assert.Equal([person], after);
        foreach (var seat in seats)
        {
            Assert.Equal(200, await seat.SignInAsync(user.UserName, password));
            seat.Dispose();
        }
    }

    /// <summary>No single device has enough of them, and still every one refuses.</summary>
    [Fact]
    public async Task Four_wrong_ones_on_each_of_five_devices_are_a_refusal_that_is_told_and_lifted()
    {
        var admin = await factory.AdministratorAsync();
        var user = await AdministratorNamedAsync("bes.cihazda.dort");
        var seats = await Seat.SignedInAsync(factory, admin, user, 5);
        foreach (var seat in seats)
        {
            await seat.GuessAsync(user.UserName, 4);
        }

        var refused = await seats[0].SignInAsync(user.UserName);
        var before = await LinesOfAsync(user);
        var lifted = await RunAsync("activate", user.UserName);
        var after = await LinesOfAsync(user);

        Assert.Equal(423, refused);
        Assert.EndsWith("saatine kadar): bütün onaylı cihazlarda", Assert.Single(before.Skip(1)), StringComparison.Ordinal);
        Assert.Contains("aktif ve kilidi açık", lifted.Out, StringComparison.Ordinal);
        Assert.Single(after);
        foreach (var seat in seats)
        {
            Assert.Equal(200, await seat.SignInAsync(user.UserName));
            seat.Dispose();
        }
    }

    /// <summary>A closed device refuses nobody, so there is nothing to lift; but opened again in time it would go on with the old wrong ones.</summary>
    [Theory]
    [InlineData(Closing.Revoked)]
    [InlineData(Closing.OpenToOthers)]
    public async Task After_activate_no_wrong_password_counts_any_more_though_nobody_was_refused(Closing closing)
    {
        var admin = await factory.AdministratorAsync();
        var (user, other) = (await AdministratorNamedAsync($"sayisi.kalan.{closing}"), await AdministratorNamedAsync($"yerine.gelen.{closing}"));
        using var closed = await Seat.SignedInAsync(factory, admin, Door.Web, user);
        using var own = await Seat.SignedInAsync(factory, admin, Door.App, user);
        await closed.GuessAsync(user.UserName, 5);
        await own.GuessAsync(user.UserName, 3);
        await CloseAsync(closed, closing, other);

        var activated = await RunAsync("activate", user.UserName);
        await LiveDevices.ApproveAsync(admin, closed.DeviceId, Channels.Computer);

        Assert.Equal(0, activated.Code);
        Assert.Contains($"{user.UserName} zaten aktif ve kilitli değil.", activated.Out, StringComparison.Ordinal);
        Assert.Empty(activated.Journal);
        Assert.Equal(200, await closed.SignInAsync(user.UserName));
        Assert.Equal([401, 401, 401, 401, 423], await own.GuessAsync(user.UserName, 5));
    }

    /// <summary>The running service counts the attempts from unapproved browsers itself, where the command does not reach.</summary>
    [Fact]
    public async Task Lifting_a_lock_says_what_it_does_not_lift()
    {
        var user = await AdministratorNamedAsync("yeni.tarayicida");

        var nothing = await RunAsync("activate", user.UserName);

        Assert.Equal(0, nothing.Code);
        Assert.Contains("15 dakika", nothing.Out, StringComparison.Ordinal);
        Assert.Contains("servisi yeniden başlatın", nothing.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_new_password_that_is_not_enough_says_what_comes_next()
    {
        var admin = await factory.AdministratorAsync();
        var user = await AdministratorNamedAsync("sifre.yetmez", workNetworkOnly: true);
        using (var passive = await admin.PutAsJsonAsync($"/api/users/{user.Id}/status", new SetUserStatusRequest(false)))
        {
            Assert.Equal(HttpStatusCode.OK, passive.StatusCode);
        }

        var reset = await RunAsync([NewPassword, NewPassword], "reset-password", user.UserName);
        await RunAsync("activate", user.UserName);
        await RunAsync("clear-work-network", user.UserName);
        var enough = await RunAsync([NewPassword, NewPassword], "reset-password", user.UserName);

        Assert.Equal((0, 0), (reset.Code, enough.Code));
        Assert.Contains($"otomasyon-admin activate {user.UserName}", reset.Out, StringComparison.Ordinal);
        Assert.Contains($"otomasyon-admin clear-work-network {user.UserName}", reset.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("otomasyon-admin", enough.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task It_names_the_database_it_works_on_and_nothing_more_of_the_connection()
    {
        var user = await AdministratorNamedAsync("hangi.veritabani", workNetworkOnly: true);
        var database = new SqlConnectionStringBuilder(factory.DatabaseConnection);

        var status = await RunAsync("status");
        var change = await RunAsync("clear-work-network", user.UserName);

        var named = $"{database.DataSource} / {database.InitialCatalog}";
        Assert.StartsWith($"Veritabanı: {named}{Environment.NewLine}", status.Out, StringComparison.Ordinal);
        Assert.Contains(named, Assert.Single(change.Journal), StringComparison.Ordinal);
        Assert.DoesNotContain("Trusted", status.Out + string.Concat(change.Journal), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task On_a_database_of_a_newer_version_it_does_nothing_and_says_so()
    {
        await using var newer = new DeviceFlowApiFactory();
        using (var _ = newer.CreateClient())
        {
            await using var connection = new SqlConnection(newer.DatabaseConnection);
            await connection.OpenAsync(Ct);
            await using var command = new SqlCommand(
                "INSERT INTO [inventory].[__EFMigrationsHistory] ([MigrationId], [ProductVersion]) VALUES ('29990101000000_FromTomorrow', '10.0.0')", connection);
            await command.ExecuteNonQueryAsync(Ct);
        }

        var io = new Recorded();
        var code = await AdminCommand.RunAsync(["status"], Configuration(newer.DatabaseConnection), io, Ct);

        Assert.Equal(1, code);
        Assert.Contains("29990101000000_FromTomorrow", io.ErrorText, StringComparison.Ordinal);
        Assert.Empty(io.OutText);
    }

    [Fact]
    public async Task A_new_password_ends_the_sessions_and_is_never_shown()
    {
        var user = await AdministratorNamedAsync("sifresini.unutan");
        using var browser = new BrowserClient(factory);
        using (var first = await browser.LoginAsync(user.UserName, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.Forbidden, first.StatusCode);
        }

        var admin = await factory.AdministratorAsync();
        var device = (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices")).Single(d => d.RequestedBy?.Id == user.Id);
        Assert.Equal(0, (await RunAsync("approve-device", device.Id.ToString(), "--kind", "desktop")).Code);
        using (var signedIn = await browser.LoginAsync(user.UserName, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);
        }

        var reset = await RunAsync([NewPassword, NewPassword], "reset-password", user.UserName);

        Assert.Equal(0, reset.Code);
        using var me = await browser.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        using var login = await browser.LoginAsync(user.UserName, NewPassword);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.DoesNotContain(NewPassword, reset.Out + reset.Error + string.Concat(reset.Journal), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_password_mistyped_or_too_weak_changes_nothing()
    {
        var user = await AdministratorNamedAsync("yanlis.yazan");

        var differ = await RunAsync([NewPassword, "Baska-sifre-9"], "reset-password", user.UserName);
        var weak = await RunAsync(["kisa", "kisa"], "reset-password", user.UserName);
        var none = await RunAsync([string.Empty, string.Empty], "reset-password", user.UserName);

        Assert.All([differ, weak, none], r => Assert.Equal(1, r.Code));
        Assert.All([differ, weak, none], r => Assert.Empty(r.Journal));
        Assert.Contains("en az 8 karakter", weak.Error, StringComparison.Ordinal);
        using var browser = new BrowserClient(factory);
        using var login = await browser.LoginAsync(user.UserName, TestUsers.Password);
        Assert.Contains("onayı bekliyor", await login.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task From_a_pipe_the_password_is_one_line()
    {
        var user = await AdministratorNamedAsync("borudan.gelen");
        var io = new Recorded { In = new StringReader(NewPassword + "\r\nsonrası") };

        Assert.Equal(0, await RunAsync(io, "reset-password", user.UserName));

        using var browser = new BrowserClient(factory);
        using var login = await browser.LoginAsync(user.UserName, NewPassword);
        Assert.Contains("onayı bekliyor", await login.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("clear-work-network")]
    [InlineData("activate")]
    [InlineData("reset-password")]
    public async Task Only_administrators_are_changed(string command)
    {
        var admin = await factory.AdministratorAsync();
        var seller = await TestUsers.CreateAsync(admin.Http, $"satis.{command}", [], workNetworkOnly: true);

        var other = await RunAsync([NewPassword, NewPassword], command, seller.UserName);
        var unknown = await RunAsync([NewPassword, NewPassword], command, "boyle.biri.yok");

        Assert.Equal((1, 1), (other.Code, unknown.Code));
        Assert.Contains("Yönetici", other.Error, StringComparison.Ordinal);
        Assert.Contains("boyle.biri.yok", unknown.Error, StringComparison.Ordinal);
        Assert.Empty(other.Journal);
        Assert.True((await UserAsync(seller.Id)).WorkNetworkOnly);
    }

    [Theory]
    [InlineData]
    [InlineData("sil")]
    [InlineData("approve-device")]
    [InlineData("approve-device", "123", "--kind", "phone")]
    [InlineData("approve-device", "0199c0de-0000-7000-8000-000000000000", "--kind", "tablet")]
    [InlineData("activate")]
    [InlineData("reset-password", "yonetici", "Sifre-burada-1")]
    public async Task What_it_does_not_understand_is_answered_with_how_to_write_it(params string[] command)
    {
        var result = await RunAsync([NewPassword, NewPassword], command);

        Assert.Equal(2, result.Code);
        Assert.Contains("reset-password <kullanıcı>", result.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("Sifre-burada-1", result.Out + result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task It_makes_no_database_and_says_what_is_missing()
    {
        var name = $"Otomasyon_Test_{Guid.NewGuid():N}";
        var connection = new SqlConnectionStringBuilder(factory.DatabaseConnection) { InitialCatalog = name }.ConnectionString;
        var io = new Recorded();

        var code = await AdminCommand.RunAsync(["status"], Configuration(connection), io, Ct);
        var unset = await AdminCommand.RunAsync(["status"], new ConfigurationBuilder().Build(), io, Ct);

        Assert.Equal((1, 1), (code, unset));
        Assert.Contains("ConnectionStrings__Otomasyon", io.ErrorText, StringComparison.Ordinal);
        await using var master = new SqlConnection(new SqlConnectionStringBuilder(connection) { InitialCatalog = "master" }.ConnectionString);
        await master.OpenAsync(Ct);
        await using var look = new SqlCommand("SELECT COUNT(*) FROM sys.databases WHERE name = @name", master);
        look.Parameters.AddWithValue("@name", name);
        Assert.Equal(0, await look.ExecuteScalarAsync(Ct));
    }

    private static IConfiguration Configuration(string connection) =>
        new ConfigurationBuilder().AddInMemoryCollection([new("ConnectionStrings:Otomasyon", connection)]).Build();

    private Task<int> RunAsync(Recorded io, params string[] command) =>
        AdminCommand.RunAsync(command, Configuration(factory.DatabaseConnection), io, Ct);

    private Task<Result> RunAsync(params string[] command) => RunAsync([], command);

    private async Task<Result> RunAsync(string[] typed, string[] command) => await RunTypedAsync(typed, command);

    private Task<Result> RunAsync(string[] typed, string command, string user) => RunTypedAsync(typed, [command, user]);

    private async Task<Result> RunTypedAsync(string[] typed, string[] command)
    {
        var io = new Recorded { Typed = new Queue<string>(typed) };
        var code = await RunAsync(io, command);
        return new Result(code, io.OutText, io.ErrorText, io.Journal);
    }

    /// <summary>How a browser is closed to a user who could sign in on it.</summary>
    public enum Closing
    {
        Revoked = 1,
        OpenToOthers = 2,
    }

    private async Task CloseAsync(Seat seat, Closing closing, UserSummary other)
    {
        var admin = await factory.AdministratorAsync();
        if (closing == Closing.OpenToOthers)
        {
            await LiveDevices.ApproveAsync(admin, seat.DeviceId, Channels.Computer, [other.Id]);
            return;
        }

        using var revoke = await admin.PostAsJsonAsync($"/api/devices/{seat.DeviceId}/revoke", new { });
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
    }

    private static string RefusedLine(DateTimeOffset until, string where) => $"      kilitli ({IstanbulTime.Of(until):dd.MM.yyyy HH:mm} saatine kadar): {where}";

    private static string NameOf(Seat seat) => $"{seat.DeviceId}  Cihaz {seat.DeviceId.ToString("N")[..6]}";

    /// <summary>What <c>status</c> says of the administrator, with the lines that belong to it.</summary>
    private async Task<List<string>> LinesOfAsync(UserSummary user)
    {
        var lines = (await RunAsync("status")).Out.Split(Environment.NewLine).SkipWhile(l => !l.StartsWith($"  {user.UserName} (", StringComparison.Ordinal)).ToList();
        return [lines[0], .. lines.Skip(1).TakeWhile(l => l.StartsWith("      ", StringComparison.Ordinal))];
    }

    private async Task<UserSummary> AdministratorNamedAsync(string userName, bool workNetworkOnly = false)
    {
        var admin = await factory.AdministratorAsync();
        var role = (await admin.GetFromJsonAsync<List<RoleReference>>("/api/users/assignable-roles")).Single(r => r.Name == StartingRoles.Administrator);
        using var create = await admin.PostAsJsonAsync(
            "/api/users", new CreateUserRequest(userName, $"Test {userName}", TestUsers.Password, RoleIds: [role.Id], WorkNetworkOnly: workNetworkOnly));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        return (await create.Content.ReadFromJsonAsync<UserSummary>(Ct))!;
    }

    private async Task<RegisteredDeviceSummary> DeviceOfAsync(Guid requester) =>
        (await (await factory.AdministratorAsync()).GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices")).Single(d => d.RequestedBy?.Id == requester);

    private async Task<UserSummary> UserAsync(Guid id) =>
        (await (await factory.AdministratorAsync()).GetFromJsonAsync<List<UserSummary>>("/api/users")).Single(u => u.Id == id);

    private sealed record Result(int Code, string Out, string Error, IReadOnlyList<string> Journal);

    private sealed class Recorded : IAdminTerminal
    {
        private readonly StringWriter output = new();
        private readonly StringWriter error = new();

        public Queue<string>? Typed { get; init; }

        public TextReader In { get; init; } = TextReader.Null;

        public List<string> Journal { get; } = [];

        public string OutText => output.ToString();

        public string ErrorText => error.ToString();

        public TextWriter Out => output;

        public TextWriter Error => error;

        public bool CanAsk => Typed is not null;

        public string AskHidden(string prompt) => Typed!.Dequeue();

        public bool WriteToJournal(string message)
        {
            Journal.Add(message);
            return true;
        }
    }
}
