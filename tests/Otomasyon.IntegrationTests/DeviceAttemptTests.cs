using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Wrong passwords on approved devices (ADR 0004): they count for the user on that device alone, so the copied key of one device keeps
/// nobody out of the others, and guessing stays as limited as it was, over all ways in.
/// </summary>
public sealed class DeviceAttemptTests(DeviceAttemptTests.Factory factory) : IClassFixture<DeviceAttemptTests.Factory>
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Everybody may use the shop's computer. Somebody who has left copied its key and types wrong passwords in a colleague's name from
    /// outside; the colleague goes on with the right one on a device of their own.
    /// </summary>
    [Theory]
    [InlineData(Door.Web, Door.Web)]
    [InlineData(Door.App, Door.App)]
    [InlineData(Door.Web, Door.App)]
    [InlineData(Door.App, Door.Web)]
    public async Task Whoever_copied_the_key_of_a_shared_device_keeps_no_colleague_out_of_their_own(Door copied, Door own)
    {
        var admin = await factory.AdministratorAsync();
        var (thief, colleague) = (await UserAsync("ayrilan"), await UserAsync("meslektas"));
        using var shared = await SignedInAsync(copied, thief);
        using var mine = await SignedInAsync(own, colleague);
        using (var leaves = await admin.PutAsJsonAsync($"/api/users/{thief.Id}/status", new SetUserStatusRequest(false)))
        {
            Assert.Equal(HttpStatusCode.OK, leaves.StatusCode);
        }

        using var copy = new Seat(factory, copied, shared.Key, "203.0.113.9");
        var guesses = await copy.GuessAsync(colleague.UserName, 7);

        Assert.Equal([401, 401, 401, 401, 423, 423, 423], guesses);
        Assert.Equal(200, await mine.SignInAsync(colleague.UserName));
    }

    [Theory]
    [InlineData(Door.Web)]
    [InlineData(Door.App)]
    public async Task The_device_is_refused_for_that_user_alone_and_no_longer_for_what_is_sent_meanwhile(Door door)
    {
        var (user, other) = (await UserAsync("reddedilen"), await UserAsync("yanindaki"));
        using var shop = await SignedInAsync(door, user);
        var guesses = await shop.GuessAsync(user.UserName, 5);
        try
        {
            factory.Clock.Offset = TimeSpan.FromMinutes(14);
            var (right, beside) = (await shop.SignInAsync(user.UserName), await shop.SignInAsync(other.UserName));
            await shop.GuessAsync(user.UserName, 3);
            factory.Clock.Offset = TimeSpan.FromMinutes(15.5);
            var after = await shop.SignInAsync(user.UserName);

            Assert.Equal([401, 401, 401, 401, 423], guesses);
            Assert.Equal((423, 200, 200), (right, beside, after));
        }
        finally
        {
            factory.Clock.Offset = TimeSpan.Zero;
        }
    }

    [Fact]
    public async Task Wrong_passwords_are_forgotten_some_time_after_the_last_one_and_not_after_the_first()
    {
        var (slow, later) = (await UserAsync("agir.agir"), await UserAsync("sonra.gelen"));
        using var shop = await SignedInAsync(Door.Web, slow);
        try
        {
            await shop.GuessAsync(later.UserName, 4);
            var answers = await shop.GuessAsync(slow.UserName, 3);
            factory.Clock.Offset = TimeSpan.FromMinutes(14);
            answers.AddRange(await shop.GuessAsync(slow.UserName, 1));
            factory.Clock.Offset = TimeSpan.FromMinutes(28);
            answers.AddRange(await shop.GuessAsync(slow.UserName, 1));

            Assert.Equal([401, 401, 401, 401, 423], answers);
            Assert.Equal([401, 401, 401, 401, 423], await shop.GuessAsync(later.UserName, 5));
        }
        finally
        {
            factory.Clock.Offset = TimeSpan.Zero;
        }
    }

    /// <summary>It takes the keys of four devices; then the user is refused on every one.</summary>
    [Fact]
    public async Task Twenty_wrong_passwords_over_all_devices_refuse_every_one_until_enough_of_them_are_old()
    {
        var (user, other) = (await UserAsync("her.cihazda"), await UserAsync("bu.cihazda"));
        var seats = await SignedInAsync(user, 6);
        try
        {
            await seats[0].GuessAsync(user.UserName, 5);
            await seats[1].GuessAsync(user.UserName, 5);
            factory.Clock.Offset = TimeSpan.FromMinutes(5);
            await seats[2].GuessAsync(user.UserName, 5);
            var nineteen = await seats[3].GuessAsync(user.UserName, 4);
            var twentieth = await seats[4].GuessAsync(user.UserName, 1);
            var (used, untouched, beside) = (await seats[3].SignInAsync(user.UserName), await seats[5].SignInAsync(user.UserName), await seats[5].SignInAsync(other.UserName));

            Assert.Equal([401, 401, 401, 401], nineteen);
            Assert.Equal([423], twentieth);
            Assert.Equal((423, 423, 200), (used, untouched, beside));

            // The first ten are over. Where five came later the device is still refused for these.
            factory.Clock.Offset = TimeSpan.FromMinutes(15.5);
            Assert.Equal(200, await seats[5].SignInAsync(user.UserName));
            Assert.Equal(200, await seats[3].SignInAsync(user.UserName));
            Assert.Equal(423, await seats[2].SignInAsync(user.UserName));
        }
        finally
        {
            factory.Clock.Offset = TimeSpan.Zero;
            seats.ForEach(s => s.Dispose());
        }
    }

    /// <summary>Twenty on the approved devices and thirty-five as a stranger, however many devices and networks somebody has.</summary>
    [Fact]
    public async Task Over_all_ways_in_together_a_password_is_looked_at_fifty_five_times_and_no_more()
    {
        var user = await UserAsync("her.yoldan");
        var seats = await SignedInAsync(user, 5);
        var before = factory.Hasher.Looks;

        foreach (var seat in seats)
        {
            await seat.GuessAsync(user.UserName, 6);
        }

        for (var i = 0; i < 60; i++)
        {
            using var stranger = new Seat(factory, i % 2 == 0 ? Door.Web : Door.App, address: $"203.0.113.{100 + i}");
            await stranger.GuessAsync(user.UserName, 1);
        }

        Assert.Equal(55, factory.Hasher.Looks - before);
        seats.ForEach(s => s.Dispose());
    }

    /// <summary>The looks last until all the others are answered, so none of these waited to see what came of the first five.</summary>
    [Theory]
    [InlineData(Door.Web)]
    [InlineData(Door.App)]
    public async Task Sent_at_once_on_one_device_no_more_than_five_are_looked_at(Door door)
    {
        var user = await UserAsync("bir.anda");
        using var shop = await SignedInAsync(door, user);
        var before = factory.Hasher.Looks;
        using var othersAnswered = new ManualResetEventSlim();
        factory.Hasher.Before = () => othersAnswered.Wait(Patience, Ct);
        try
        {
            var attempts = Enumerable.Range(0, 12).Select(_ => shop.SignInAsync(user.UserName, Seat.Wrong)).ToList();
            for (var answered = 0; answered < 7; answered = attempts.Count(a => a.IsCompleted))
            {
                await Task.WhenAny(attempts.Where(a => !a.IsCompleted)).WaitAsync(Patience, Ct);
            }

            othersAnswered.Set();
            var answers = await Task.WhenAll(attempts);

            Assert.Equal(5, factory.Hasher.Looks - before);
            Assert.Equal((4, 8), (answers.Count(a => a == 401), answers.Count(a => a == 423)));
        }
        finally
        {
            othersAnswered.Set();
            factory.Hasher.Before = null;
        }
    }

    [Fact]
    public async Task Sent_at_once_on_many_devices_no_more_than_twenty_are_looked_at()
    {
        var user = await UserAsync("her.yerden.bir.anda");
        var seats = await SignedInAsync(user, 5);
        var before = factory.Hasher.Looks;

        var answers = await Task.WhenAll(seats.SelectMany(s => Enumerable.Range(0, 6).Select(_ => s.SignInAsync(user.UserName, Seat.Wrong))));

        Assert.Equal(20, factory.Hasher.Looks - before);
        Assert.All(answers, a => Assert.True(a is 401 or 423, $"{a}"));
        Assert.Equal(423, await seats[4].SignInAsync(user.UserName));
        seats.ForEach(s => s.Dispose());
    }

    /// <summary>When the caller hangs up: as soon as the attempt is counted, or while the password is looked at.</summary>
    public enum Moment
    {
        Counted = 1,
        LookedAt = 2,
    }

    /// <summary>Hanging up is no way to guess for nothing, nor to stay out of the log.</summary>
    [Theory]
    [InlineData(Moment.Counted)]
    [InlineData(Moment.LookedAt)]
    public async Task An_attempt_whose_caller_hangs_up_is_counted_and_logged_all_the_same(Moment moment)
    {
        var address = $"203.0.113.{30 + (int)moment}";
        var user = await UserAsync("telefonu.kapatan");
        using var shop = await SignedInAsync(Door.Web, user);

        await HangUpAsync(moment, shop.Key, user.UserName, Seat.Wrong, address);

        Assert.Contains(", cihaz ", Assert.Single(factory.Lines, l => l.Contains(address, StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Equal([401, 401, 401, 423], await shop.GuessAsync(user.UserName, 4));
    }

    [Theory]
    [InlineData(Moment.Counted)]
    [InlineData(Moment.LookedAt)]
    public async Task The_right_password_of_a_caller_who_hangs_up_clears_the_count_all_the_same(Moment moment)
    {
        var user = await UserAsync("dogru.ve.kapatan");
        using var shop = await SignedInAsync(Door.Web, user);
        await shop.GuessAsync(user.UserName, 3);

        await HangUpAsync(moment, shop.Key, user.UserName, TestUsers.Password, $"203.0.113.{40 + (int)moment}");

        Assert.Equal([401, 401, 401, 401, 423], await shop.GuessAsync(user.UserName, 5));
    }

    /// <summary>Whoever has the password and hangs up must not stay out of the log either.</summary>
    [Theory]
    [InlineData(false, "şifre doğru, cihaz onaysız")]
    [InlineData(true, "şifre doğru, işyeri ağı dışından")]
    public async Task A_right_password_that_lets_nobody_in_is_logged_though_the_caller_hung_up(bool workNetworkOnly, string reason)
    {
        var address = workNetworkOnly ? "203.0.113.45" : "203.0.113.46";
        var user = await TestUsers.CreateAsync(
            (await factory.AdministratorAsync()).Http, $"sifresi.bilinen.{Guid.NewGuid().ToString("N")[..6]}", [], workNetworkOnly: workNetworkOnly);

        await HangUpAsync(Moment.LookedAt, null, user.UserName, TestUsers.Password, address);

        Assert.StartsWith($"Başarısız giriş ({reason})", Assert.Single(factory.Lines, l => l.Contains(address, StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    private async Task HangUpAsync(Moment moment, string? key, string userName, string password, string address)
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        if (moment == Moment.Counted)
        {
            factory.Commits.OnTheNextCommit(caller.Cancel);
        }
        else
        {
            factory.Hasher.Before = caller.Cancel;
        }

        try
        {
            var body = JsonSerializer.SerializeToUtf8Bytes(new LoginRequest(userName, password), JsonSerializerOptions.Web);
            await factory.Server.SendAsync(
                http =>
                {
                    (http.Request.Method, http.Request.Scheme, http.Request.Host) = ("POST", "https", new HostString("localhost"));
                    http.Request.Path = "/api/auth/login";
                    http.Request.Headers.Cookie = key is null ? default : $"{BrowserClient.DeviceCookie}={key}";
                    http.Request.Headers[TestRemoteIpStartupFilter.Header] = address;
                    (http.Request.ContentType, http.Request.ContentLength, http.Request.Body) = ("application/json", body.Length, new MemoryStream(body));
                    http.Features.Set<IHttpRequestBodyDetectionFeature>(new HasBody());
                },
                caller.Token);
        }
        catch (OperationCanceledException)
        {
            // Nobody is there to get the answer.
        }
        finally
        {
            factory.Hasher.Before = null;
        }

        Assert.True(caller.IsCancellationRequested);
    }

    /// <summary>Hashing takes its time, and an administrator who changes the user must not wait for it.</summary>
    [Fact]
    public async Task While_a_password_is_looked_at_the_user_can_be_changed()
    {
        var admin = await factory.AdministratorAsync();
        var user = await UserAsync("degistirilen");
        using var shop = await SignedInAsync(Door.Web, user);
        HttpStatusCode? changed = null;
        factory.Hasher.Before = () =>
        {
            using var change = Task.Run(() => admin.PutAsJsonAsync($"/api/users/{user.Id}", new UpdateUserRequest("Yeni Adı", null, null)), Ct)
                .WaitAsync(Patience, Ct).GetAwaiter().GetResult();
            changed = change.StatusCode;
        };
        int signedIn;
        try
        {
            signedIn = await shop.SignInAsync(user.UserName);
        }
        finally
        {
            factory.Hasher.Before = null;
        }

        Assert.Equal((HttpStatusCode.OK, 200), (changed, signedIn));
    }

    [Fact]
    public async Task A_restart_of_the_server_forgets_no_wrong_password_of_an_approved_device()
    {
        var user = await UserAsync("yeniden.baslayan");
        using var shop = await SignedInAsync(Door.Web, user);
        using var app = await SignedInAsync(Door.App, user);
        await shop.GuessAsync(user.UserName, 5);
        await app.GuessAsync(user.UserName, 3);

        await using var restarted = new Restarted(factory);
        using var shopAfter = new Seat(restarted, Door.Web, shop.Key);
        using var appAfter = new Seat(restarted, Door.App, app.Key);

        Assert.Equal(423, await shopAfter.SignInAsync(user.UserName));
        Assert.Equal([401, 423], await appAfter.GuessAsync(user.UserName, 2));
    }

    [Fact]
    public async Task The_right_password_clears_the_count_of_its_own_device_and_of_no_other()
    {
        var user = await UserAsync("sonunda.dogru");
        using var shop = await SignedInAsync(Door.Web, user);
        using var app = await SignedInAsync(Door.App, user);
        await shop.GuessAsync(user.UserName, 4);
        await app.GuessAsync(user.UserName, 4);

        Assert.Equal(200, await shop.SignInAsync(user.UserName));

        Assert.Equal([401, 401, 401, 401, 423], await shop.GuessAsync(user.UserName, 5));
        Assert.Equal([423], await app.GuessAsync(user.UserName, 1));
    }

    [Fact]
    public async Task A_new_password_given_on_the_users_screen_lifts_the_refusal_of_every_device()
    {
        const string password = "Yepyeni-sifre-3";
        var admin = await factory.AdministratorAsync();
        var user = await UserAsync("yeni.sifreli");
        var seats = await SignedInAsync(user, 5);
        foreach (var seat in seats.Take(4))
        {
            await seat.GuessAsync(user.UserName, 5);
        }

        var refused = await seats[4].SignInAsync(user.UserName);
        using var reset = await admin.PostAsJsonAsync($"/api/users/{user.Id}/password", new ResetPasswordRequest(password));

        Assert.Equal((423, HttpStatusCode.NoContent), (refused, reset.StatusCode));
        foreach (var seat in seats)
        {
            Assert.Equal(200, await seat.SignInAsync(user.UserName, password));
            seat.Dispose();
        }
    }

    /// <summary>The administrator sees an error and takes the old password for the one that holds.</summary>
    [Fact]
    public async Task A_new_password_whose_refusals_cannot_be_lifted_is_not_given()
    {
        const string password = "Yepyeni-sifre-3";
        var admin = await factory.AdministratorAsync();
        var user = await UserAsync("yarim.kalan");
        using var refused = await SignedInAsync(Door.Web, user);
        using var own = await SignedInAsync(Door.App, user);
        await refused.GuessAsync(user.UserName, 5);

        factory.Lifting.Fails = true;
        try
        {
            using var reset = await admin.PostAsJsonAsync($"/api/users/{user.Id}/password", new ResetPasswordRequest(password));
            Assert.Equal(HttpStatusCode.InternalServerError, reset.StatusCode);
        }
        finally
        {
            factory.Lifting.Fails = false;
        }

        Assert.Equal((401, 200), (await own.SignInAsync(user.UserName, password), await own.SignInAsync(user.UserName)));
        Assert.Equal(423, await refused.SignInAsync(user.UserName));
    }

    /// <summary>Nobody learns from an answer whether the name exists, or whether a device or everything is refused.</summary>
    [Theory]
    [InlineData(Door.Web)]
    [InlineData(Door.App)]
    public async Task An_approved_device_is_answered_in_the_words_a_stranger_gets_and_a_name_nobody_has(Door door)
    {
        var user = await UserAsync("ayni.cevap");
        using var own = await SignedInAsync(door, user);
        using var stranger = new Seat(factory, door, address: "203.0.113.50");

        var approved = await AnswersAsync(own, user.UserName);
        var outside = await AnswersAsync(stranger, user.UserName);
        var nobody = await AnswersAsync(stranger, $"hic.olmayan.{Guid.NewGuid().ToString("N")[..6]}");

        List<(int, string?)> expected =
        [
            .. Enumerable.Repeat((401, (string?)"Kullanıcı adı veya şifre hatalı."), 4),
            .. Enumerable.Repeat((423, (string?)"Çok fazla hatalı deneme yapıldı. Bir süre sonra tekrar deneyin ya da yöneticinize başvurun."), 3),
        ];
        Assert.Equal(expected, approved);
        Assert.Equal(expected, outside);
        Assert.Equal(expected, nobody);

        // Six wrong ones and then the right one.
        static async Task<List<(int Status, string? Title)>> AnswersAsync(Seat seat, string userName)
        {
            List<(int, string?)> answers = [];
            for (var i = 0; i < 7; i++)
            {
                answers.Add(await seat.AnswerAsync(userName, i < 6 ? Seat.Wrong : TestUsers.Password));
            }

            return answers;
        }
    }

    /// <summary>Identity's own lock of the whole account may still stand in a row from before.</summary>
    [Fact]
    public async Task An_old_lock_of_the_account_keeps_nobody_out()
    {
        var user = await UserAsync("eskiden.kilitli");
        using var web = await SignedInAsync(Door.Web, user);
        using var app = await SignedInAsync(Door.App, user);
        using var fresh = new Seat(factory, Door.Web, address: "203.0.113.51");
        await DesktopDevices.SqlAsync(
            factory,
            $"UPDATE [identity].[AspNetUsers] SET [LockoutEnabled] = 1, [AccessFailedCount] = 4, [LockoutEnd] = '{factory.Clock.GetUtcNow().AddYears(1):O}' WHERE [Id] = '{user.Id}'");

        Assert.Equal((200, 200, 403), (await web.SignInAsync(user.UserName), await app.SignInAsync(user.UserName), await fresh.SignInAsync(user.UserName)));
        Assert.Equal([401], await web.GuessAsync(user.UserName, 1));
    }

    /// <summary>Otherwise whoever has many keys would get new guesses for each one that is found out.</summary>
    [Fact]
    public async Task The_wrong_passwords_of_a_device_that_was_revoked_meanwhile_still_count_among_the_twenty()
    {
        var admin = await factory.AdministratorAsync();
        var user = await UserAsync("iptalden.sonra");
        var seats = await SignedInAsync(user, 5);
        foreach (var seat in seats.Take(4))
        {
            await seat.GuessAsync(user.UserName, 5);
        }

        using (var revoke = await admin.PostAsJsonAsync($"/api/devices/{seats[0].DeviceId}/revoke", new { }))
        {
            Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        }

        Assert.Equal(423, await seats[4].SignInAsync(user.UserName));
        seats.ForEach(s => s.Dispose());
    }

    [Fact]
    public async Task The_time_in_the_settings_is_the_one_a_device_refuses_for()
    {
        await using var patient = new FortyMinutes();
        var admin = await patient.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, "kirk.dakika", []);
        using var shop = await Seat.SignedInAsync(patient, admin, Door.Web, user);
        await shop.GuessAsync(user.UserName, 5);

        patient.Clock.Offset = TimeSpan.FromMinutes(39);
        var before = await shop.SignInAsync(user.UserName);
        patient.Clock.Offset = TimeSpan.FromMinutes(40.5);
        var after = await shop.SignInAsync(user.UserName);

        Assert.Equal((423, 200), (before, after));
    }

    /// <summary>
    /// An approval holds the row of the device and then looks at the rows of its users; a wrong password holds the user's row and then looks at
    /// the device's. If one of the two looks waited for the other's hold, SQL Server would end one of them.
    /// </summary>
    [Fact]
    public async Task A_wrong_password_while_its_device_is_approved_anew_is_counted_and_no_deadlock()
    {
        var user = await UserAsync("onayla.yarisan");
        using var shop = await SignedInAsync(Door.Web, user);
        await using var connection = new SqlConnection(factory.DatabaseConnection);
        await connection.OpenAsync(Ct);
        await using var approval = (SqlTransaction)await connection.BeginTransactionAsync(Ct);
        await RunAsync($"UPDATE [identity].[RegisteredDevices] SET [AllowAllUsers] = 0 WHERE [Id] = '{shop.DeviceId}'");

        var guess = shop.SignInAsync(user.UserName, Seat.Wrong);
        for (var i = 0; i < 400 && !guess.IsCompleted && await DesktopDevices.HeldUpAsync(factory) == 0; i++)
        {
            await Task.Delay(25, Ct);
        }

        var raced = !guess.IsCompleted;
        await RunAsync($"INSERT INTO [identity].[RegisteredDeviceUsers] ([DeviceId], [UserId], [CreatedAt]) VALUES ('{shop.DeviceId}', '{user.Id}', SYSDATETIMEOFFSET())");
        await approval.CommitAsync(Ct);

        Assert.True(raced, "The attempt did not wait for the approval, so nothing was raced.");
        Assert.Equal(401, await guess);
        Assert.Equal([401, 401, 401, 423], await shop.GuessAsync(user.UserName, 4));

        async Task RunAsync(string sql)
        {
            await using var command = new SqlCommand(sql, connection, approval) { CommandTimeout = 10 };
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }
    }

    [Fact]
    public async Task A_device_and_a_user_that_are_deleted_take_their_counts_along()
    {
        var (owner, gone, stays) = (await UserAsync("cihazi.olan"), await UserAsync("silinen"), await UserAsync("kalan"));
        using var shop = await SignedInAsync(Door.Web, owner);
        using var app = await SignedInAsync(Door.App, owner);
        foreach (var user in new[] { gone, stays })
        {
            await shop.GuessAsync(user.UserName, 1);
            await app.GuessAsync(user.UserName, 1);
        }

        await DesktopDevices.SqlAsync(factory, $"DELETE FROM [identity].[RegisteredDevices] WHERE [Id] = '{shop.DeviceId}'");
        await DesktopDevices.SqlAsync(factory, $"DELETE FROM [identity].[AspNetUsers] WHERE [Id] = '{gone.Id}'");

        Assert.Equal((0, 1), (await CountsAsync($"[DeviceId] = '{shop.DeviceId}' OR [UserId] = '{gone.Id}'"), await CountsAsync($"[UserId] = '{stays.Id}'")));

        Task<int> CountsAsync(string which) => DesktopDevices.SqlAsync(factory, $"SELECT COUNT(*) FROM [identity].[WrongPasswordCounts] WHERE {which}");
    }

    private async Task<UserSummary> UserAsync(string name) =>
        await TestUsers.CreateAsync((await factory.AdministratorAsync()).Http, $"{name}.{Guid.NewGuid().ToString("N")[..6]}", []);

    private async Task<Seat> SignedInAsync(Door door, UserSummary user) =>
        await Seat.SignedInAsync(factory, await factory.AdministratorAsync(), door, user);

    private async Task<List<Seat>> SignedInAsync(UserSummary user, int devices) =>
        await Seat.SignedInAsync(factory, await factory.AdministratorAsync(), user, devices);

    /// <summary>A request put to the server as it is has no body unless it says so.</summary>
    private sealed class HasBody : IHttpRequestBodyDetectionFeature
    {
        public bool CanHaveBody => true;
    }

    /// <summary>The server after a restart: another host on the same database.</summary>
    private sealed class Restarted(Factory before) : DeviceFlowApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("ConnectionStrings:Otomasyon", before.DatabaseConnection);
        }
    }

    private sealed class FortyMinutes : DesktopApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("Identity:LockoutMinutes", "40");
        }
    }

    /// <summary>A database that will not delete wrong passwords when a test says so.</summary>
    public sealed class LiftingFault : DbCommandInterceptor
    {
        public bool Fails { get; set; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            Fails && command.CommandText.StartsWith("DELETE", StringComparison.Ordinal) && command.CommandText.Contains("[WrongPasswordCounts]", StringComparison.Ordinal)
                ? throw new InvalidOperationException("The test lets no wrong password be deleted.")
                : ValueTask.FromResult(result);
    }

    /// <summary>With the commits of its database seen as well, and the lifting of refusals made to fail.</summary>
    public sealed class Factory : WatchedFactory
    {
        public CallerGoneTests.CommitHook Commits { get; } = new();

        public LiftingFault Lifting { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.ConfigureDbContext<IdentityModuleDbContext>((_, options) => options.AddInterceptors(Commits, Lifting)));
        }
    }
}
