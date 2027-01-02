using System.Net;
using System.Net.Security;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.Sessions;
using Otomasyon.Desktop.Core.Settings;
using Otomasyon.Desktop.Device;
using Otomasyon.IntegrationTests;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Auth;

namespace Otomasyon.Desktop.Tests.Core;

public sealed class DesktopSignInTests : IDisposable
{
    private const string Password = "GIZLI-SIFRE";

    private readonly UiPump ui = new();
    private readonly FakeServer server = new();
    private readonly FakeComputer computer = new();
    private readonly TempFolder folder = new();
    private readonly TestLogs logs = new();
    private readonly ManualTimeProvider clock = new();
    private readonly ConnectionPool pool;
    private readonly DesktopSettings settings;
    private readonly DesktopSignIn signIn;

    public DesktopSignInTests()
    {
        pool = new ConnectionPool("Otomasyon-Masaustu/1.2.3 (Windows 10.0.19045; MAGAZA-PC)", server);
        settings = new DesktopSettings(folder.Path, logs.CreateLogger<DesktopSettings>()) { Server = FakeServer.Address };
        signIn = new DesktopSignIn(settings, computer, pool, ui, clock, logs);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        pool.Dispose();
        ui.Dispose();
        folder.Dispose();
        logs.Dispose();
    }

    [Fact]
    public Task The_first_sign_in_of_a_computer_shows_no_token_and_keeps_the_one_it_is_given() => ui.RunAsync(async () =>
    {
        var result = await signIn.SignInAsync("ayse", Password);

        Assert.Equal((SignInStatus.SignedIn, null, false), (result.Status, result.Text, result.ComputerNotKept));
        Assert.Equal("ayse", result.Session!.User.UserName);
        Assert.Equal("GIZLI-CIHAZ", computer.Token);
        var asked = Assert.Single(server.Requests);
        Assert.Equal((HttpMethod.Post, FakeServer.LoginPath, null, pool.UserAgent), (asked.Method, asked.Path, asked.Authorization, asked.Agent));
        Assert.Equal(new DesktopLoginRequest("ayse", Password, DeviceToken: null), Read(asked));
    });

    [Fact]
    public void A_waiting_computer_is_named_as_the_administrator_sees_it() => Assert.Equal("Masaüstü uygulaması · MAGAZA-PC", signIn.ComputerName);

    [Fact]
    public Task Its_session_speaks_with_the_token_of_the_answer() => ui.RunAsync(async () =>
    {
        var result = await signIn.SignInAsync("ayse", Password);

        using var answer = await result.Session!.SendAsync(new HttpRequestMessage(HttpMethod.Get, new Uri(FakeServer.Address, "api/stock")), Ct);

        Assert.Equal("Bearer GIZLI-OTURUM-1", Assert.Single(server.To("/api/stock")).Authorization);
    });

    [Fact]
    public Task The_next_one_shows_the_token_the_computer_was_given() => ui.RunAsync(async () =>
    {
        await signIn.SignInAsync("ayse", Password);
        await signIn.SignInAsync("mehmet", Password);

        Assert.Equal([null, "GIZLI-CIHAZ"], server.Requests.Select(asked => Read(asked).DeviceToken));
    });

    [Theory]
    [InlineData(DeviceStatus.Pending, LoginOutcome.DevicePending)]
    [InlineData(DeviceStatus.Revoked, LoginOutcome.DeviceRevoked)]
    public Task A_computer_that_is_not_let_in_keeps_the_token_it_waits_with(DeviceStatus status, LoginOutcome refusal) => ui.RunAsync(async () =>
    {
        server.Answer = (_, _) => Answer(HttpStatusCode.Forbidden, new() { ["deviceStatus"] = status.ToString(), ["deviceToken"] = "GIZLI-BEKLEYEN" });

        var result = await signIn.SignInAsync("ayse", Password);

        Assert.Equal((SignInStatus.Refused, refusal, LoginTexts.ForOutcome(refusal)), (result.Status, result.Refusal, result.Text));
        Assert.Equal("GIZLI-BEKLEYEN", computer.Token);
        Assert.Empty(settings.Names);
    });

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, LoginOutcome.InvalidCredentials)]
    [InlineData(HttpStatusCode.Locked, LoginOutcome.LockedOut)]
    [InlineData(HttpStatusCode.TooManyRequests, LoginOutcome.TooManyAttempts)]
    [InlineData(HttpStatusCode.Forbidden, LoginOutcome.NotAllowedOnDevice)]
    [InlineData(HttpStatusCode.InternalServerError, LoginOutcome.Failed)]
    [InlineData(HttpStatusCode.Found, LoginOutcome.Failed)]
    public Task A_refusal_says_why_and_changes_nothing_here(HttpStatusCode status, LoginOutcome refusal) => ui.RunAsync(async () =>
    {
        computer.Token = "GIZLI-ESKI";
        server.Answer = (_, _) => FakeServer.Status(status);

        var result = await signIn.SignInAsync("ayse", Password);

        Assert.Equal((SignInStatus.Refused, refusal, LoginTexts.ForOutcome(refusal)), (result.Status, result.Refusal, result.Text));
        Assert.NotNull(result.Text);
        Assert.Null(result.Session);
        Assert.Equal("GIZLI-ESKI", computer.Token);
        Assert.Empty(settings.Names);
    });

    [Theory]
    [InlineData("<html>Misafir ağı</html>")]
    [InlineData("{}")]
    [InlineData("""{"accessToken":"GIZLI"}""")]
    [InlineData("""{"accessToken":"","user":{"id":"b1f1b1a0-0000-0000-0000-000000000001","userName":"ayse","fullName":"","roles":[],"permissions":[]}}""")]
    public Task Somebody_elses_answer_is_no_sign_in(string body) => ui.RunAsync(async () =>
    {
        server.Answer = (_, _) => Task.FromResult<HttpResponseMessage?>(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });

        var result = await signIn.SignInAsync("ayse", Password);

        Assert.Equal((SignInStatus.Refused, LoginOutcome.Failed), (result.Status, result.Refusal));
        Assert.Empty(settings.Names);
    });

    [Fact]
    public Task A_server_that_is_not_reached_is_told_from_one_that_does_not_answer() => ui.RunAsync(async () =>
    {
        server.Answer = (_, _) => throw new HttpRequestException("bağlantı yok");
        var unreached = await signIn.SignInAsync("ayse", Password);
        // What the pool gives when nobody takes the connection within its 15 seconds.
        server.Answer = (_, _) => throw new TaskCanceledException("connect", new TimeoutException());
        var unconnected = await signIn.SignInAsync("ayse", Password);

        server.Answer = Never;
        var asking = signIn.SignInAsync("ayse", Password);
        clock.Advance(TimeSpan.FromSeconds(19.9));
        await ui.IdleAsync();
        Assert.False(asking.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(0.1));
        var unanswered = await asking;

        Assert.Equal((SignInStatus.ServerNotReached, DesktopTexts.ServerNotReached), (unreached.Status, unreached.Text));
        Assert.Equal((SignInStatus.ServerNotReached, DesktopTexts.ServerNotReached), (unconnected.Status, unconnected.Text));
        Assert.Equal((SignInStatus.NoAnswer, DesktopTexts.NoAnswer), (unanswered.Status, unanswered.Text));
    });

    /// <summary>After the address of the server or its certificate changed: "ulaşılamadı" would send the person to the network cable.</summary>
    [Fact]
    public Task A_certificate_that_is_not_trusted_is_told_as_that() => ui.RunAsync(async () =>
    {
        server.Answer = (_, _) => throw new HttpRequestException("ssl", new CertificateNotTrustedException(SslPolicyErrors.RemoteCertificateNameMismatch));

        var result = await signIn.SignInAsync("ayse", Password);

        Assert.Equal((SignInStatus.ServerNotReached, DesktopTexts.CertificateNotTrusted), (result.Status, result.Text));
    });

    [Fact]
    public Task Without_an_address_there_is_nobody_to_ask() => ui.RunAsync(async () =>
    {
        settings.Server = null;

        var result = await signIn.SignInAsync("ayse", Password);

        Assert.Equal((SignInStatus.ServerNotReached, DesktopTexts.AddressMissing), (result.Status, result.Text));
        Assert.Empty(server.Requests);
    });

    /// <summary>Asked without it, the server would take the computer for a new one, and the token that is approved would be gone.</summary>
    [Fact]
    public Task While_the_token_cannot_be_read_the_server_is_not_asked() => ui.RunAsync(async () =>
    {
        computer.Token = "GIZLI-ESKI";
        computer.CannotRead = true;

        var result = await signIn.SignInAsync("ayse", Password);

        Assert.Equal((SignInStatus.ComputerNotRead, DesktopTexts.ComputerNotRead), (result.Status, result.Text));
        Assert.Empty(server.Requests);

        computer.CannotRead = false;
        await signIn.SignInAsync("ayse", Password);
        Assert.Equal("GIZLI-ESKI", Read(Assert.Single(server.Requests)).DeviceToken);
    });

    /// <summary>A mistyped address may lead to somebody else's server: with our token that one would be this computer at ours.</summary>
    [Fact]
    public Task Another_server_is_not_told_what_this_one_knows_the_computer_by() => ui.RunAsync(async () =>
    {
        await signIn.SignInAsync("ayse", Password);
        settings.Server = new Uri("https://baska-sunucu.ornek/");

        await signIn.SignInAsync("ayse", Password);
        settings.Server = FakeServer.Address;
        await signIn.SignInAsync("ayse", Password);

        Assert.Equal([null, null, "GIZLI-CIHAZ"], server.Requests.Select(asked => Read(asked).DeviceToken));
    });

    /// <summary>The package holds it as its maker typed it, and the settings as it is read: the token belongs to the same server before and after the next start.</summary>
    [Fact]
    public Task The_server_of_a_package_gets_its_token_back_however_its_address_is_written() => ui.RunAsync(async () =>
    {
        var file = new DeviceTokenFile(folder.Of("cihaz.bin"), logs.CreateLogger<DeviceTokenFile>());
        settings.Server = new Uri("https://PAKET.ornek:443");
        await new DesktopSignIn(settings, file, pool, ui, clock, logs).SignInAsync("ayse", Password);

        var next = new DesktopSettings(folder.Path, logs.CreateLogger<DesktopSettings>());
        var again = new DesktopSignIn(next, new DeviceTokenFile(folder.Of("cihaz.bin"), logs.CreateLogger<DeviceTokenFile>()), pool, ui, clock, logs);
        await again.SignInAsync("ayse", Password);
        // Typed by hand later on, and then another one.
        next.Server = new Uri("https://paket.ornek/");
        await again.SignInAsync("ayse", Password);
        next.Server = FakeServer.Address;
        await again.SignInAsync("ayse", Password);

        Assert.Equal([null, "GIZLI-CIHAZ", "GIZLI-CIHAZ", null], server.Requests.Select(asked => Read(asked).DeviceToken));
    });

    /// <summary>It may be slow, and another program may have the file for a moment.</summary>
    [Fact]
    public Task The_window_does_not_wait_for_the_disk() => ui.RunAsync(async () =>
    {
        await signIn.SignInAsync("ayse", Password);

        Assert.Equal(2, computer.Threads.Count); // Read and written.
        Assert.DoesNotContain(Environment.CurrentManagedThreadId, computer.Threads);
    });

    [Fact]
    public Task A_token_that_cannot_be_written_stops_nobody_but_is_told() => ui.RunAsync(async () =>
    {
        computer.CannotWrite = true;
        var signedIn = await signIn.SignInAsync("ayse", Password);
        server.Answer = (_, _) => Answer(HttpStatusCode.Forbidden, new() { ["deviceStatus"] = "Pending", ["deviceToken"] = "GIZLI-BEKLEYEN" });
        var waiting = await signIn.SignInAsync("ayse", Password);

        Assert.Equal((SignInStatus.SignedIn, true), (signedIn.Status, signedIn.ComputerNotKept));
        Assert.Equal((LoginOutcome.DevicePending, true), (waiting.Refusal, waiting.ComputerNotKept));
    });

    [Fact]
    public Task A_forgotten_computer_signs_in_as_a_new_one() => ui.RunAsync(async () =>
    {
        await signIn.SignInAsync("ayse", Password);

        Assert.True(signIn.ForgetThisComputer());
        await signIn.SignInAsync("ayse", Password);

        Assert.Null(Read(server.Requests[1]).DeviceToken);
        computer.CannotWrite = true;
        Assert.False(signIn.ForgetThisComputer());
    });

    /// <summary>The answer still speaks of the computer it was when somebody began to sign in.</summary>
    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "GIZLI-BEKLEYEN")]
    public Task Forgotten_while_a_sign_in_is_on_its_way_it_stays_forgotten(bool canBeDropped, string? kept) => ui.RunAsync(async () =>
    {
        computer.Token = "GIZLI-ESKI";
        var answer = new TaskCompletionSource<HttpResponseMessage?>();
        server.Answer = (_, _) => answer.Task;
        var signingIn = signIn.SignInAsync("ayse", Password);

        computer.CannotWrite = !canBeDropped;
        Assert.Equal(canBeDropped, signIn.ForgetThisComputer());
        computer.CannotWrite = false;
        answer.SetResult(FakeServer.Json(new Dictionary<string, string> { ["deviceStatus"] = "Revoked", ["deviceToken"] = "GIZLI-BEKLEYEN" }, HttpStatusCode.Forbidden));
        var result = await signingIn;

        Assert.Equal((LoginOutcome.DeviceRevoked, false), (result.Refusal, result.ComputerNotKept));
        Assert.Equal(kept, computer.Token);
    });

    [Fact]
    public Task Forgotten_while_its_new_token_is_being_written_it_stays_forgotten() => ui.RunAsync(async () =>
    {
        computer.Writing = () => signIn.ForgetThisComputer();

        await signIn.SignInAsync("ayse", Password);

        Assert.Null(computer.Token);
    });

    [Fact]
    public Task Names_that_signed_in_are_remembered_as_the_server_writes_them() => ui.RunAsync(async () =>
    {
        server.People["AYSE"] = FakeServer.Person("ayse");

        await signIn.SignInAsync("AYSE", Password);

        Assert.Equal(["ayse"], settings.Names);
    });

    [Fact]
    public Task No_password_and_no_token_gets_into_the_settings_the_log_or_a_text() => ui.RunAsync(async () =>
    {
        computer.Token = "GIZLI-ESKI";
        var signedIn = await signIn.SignInAsync("ayse", Password);
        computer.CannotWrite = true;
        var unkept = await signIn.SignInAsync("ayse", Password);
        signIn.ForgetThisComputer();
        computer.CannotRead = true;
        var unread = await signIn.SignInAsync("ayse", Password);
        computer.CannotRead = false;
        server.Answer = (_, _) => throw new HttpRequestException("bağlantı yok");
        await signIn.SignInAsync("ayse", Password);
        await signedIn.Session!.CloseAsync();
        server.Answer = (_, _) => Task.FromResult<HttpResponseMessage?>(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"accessToken":"GIZLI"}""") });
        await signIn.SignInAsync("ayse", Password);

        string[] texts =
        [
            .. logs.Lines, .. Directory.GetFiles(folder.Path).Select(File.ReadAllText), signedIn.ToString()!, signedIn.Session.ToString()!,
            unkept.ToString()!, unread.ToString()!, signIn.ToString()!, settings.ToString()!,
        ];
        Assert.True(logs.Lines.Count >= 6, $"{logs.Lines.Count} lines");
        Assert.All(texts, text => Assert.DoesNotContain("GIZLI", text, StringComparison.OrdinalIgnoreCase));
    });

    private static DesktopLoginRequest Read(Asked asked) => JsonSerializer.Deserialize<DesktopLoginRequest>(asked.Body, JsonSerializerOptions.Web)!;

    private static Task<HttpResponseMessage?> Answer(HttpStatusCode status, Dictionary<string, string> problem) =>
        Task.FromResult<HttpResponseMessage?>(FakeServer.Json(problem, status));

    private static async Task<HttpResponseMessage?> Never(Asked asked, CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        return null;
    }
}
