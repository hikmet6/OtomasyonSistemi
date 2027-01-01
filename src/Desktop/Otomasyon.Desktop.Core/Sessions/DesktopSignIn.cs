using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Core.Settings;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Http;
using Otomasyon.Web.Ui.Auth;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Desktop.Core.Sessions;

/// <summary>
/// The sign-in at the server (ADR 0034) and what this computer is known by there. The program's list of workspaces asks it and gives the session
/// its place.
/// </summary>
public sealed class DesktopSignIn
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    private readonly DesktopSettings settings;
    private readonly IDeviceTokenStore computer;
    private readonly ConnectionPool pool;
    private readonly IUiThread ui;
    private readonly TimeProvider clock;
    private readonly ILogger logger;
    private readonly ILogger<DesktopSession> sessionLogger;

    // Moves on when the computer is forgotten: a sign-in that began before is answered with what the computer was known by then.
    private int forgotten;

    internal DesktopSignIn(DesktopSettings settings, IDeviceTokenStore computer, ConnectionPool pool, IUiThread ui, TimeProvider clock, ILoggerFactory logs)
    {
        this.settings = settings;
        this.computer = computer;
        this.pool = pool;
        this.ui = ui;
        this.clock = clock;
        logger = logs.CreateLogger<DesktopSignIn>();
        sessionLogger = logs.CreateLogger<DesktopSession>();
    }

    /// <summary>What this computer is called on the administrator's Cihazlar screen: there somebody has to find it who is to approve it.</summary>
    public string ComputerName => DeviceNames.HintFrom(Channels.DesktopApp, pool.UserAgent);

    /// <summary>
    /// Drops what the server knows this computer by, so the next sign-in registers it as a new one. For a computer whose record was revoked because
    /// somebody left: approving that record again would bring a copy of its token back to life too.
    /// </summary>
    /// <returns>False when it could not be dropped and the computer stays the one it was.</returns>
    public bool ForgetThisComputer()
    {
        try
        {
            computer.Forget();
            forgotten++;
            return true;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The token of this computer cannot be dropped.");
            return false;
        }
    }

    internal async Task<SignInResult> SignInAsync(string userName, string password)
    {
        if (settings.Server is not { } server)
        {
            return SignInResult.NotReached(DesktopTexts.AddressMissing);
        }

        var before = forgotten;
        using var http = new HttpClient(pool.CreateHandler());
        using var limit = new CancellationTokenSource(Limit, clock);
        string? known;
        try
        {
            known = await Task.Run(() => computer.Read(server));
        }
        catch (Exception exception)
        {
            // Asked without it, the server would take this computer for a new one and give it a token in the place of the one that is approved.
            logger.LogWarning(exception, "The token of this computer cannot be read just now; the server is not asked.");
            return SignInResult.ComputerNotRead();
        }

        try
        {
            var request = new DesktopLoginRequest(userName, password, known);
            using var answer = await http.PostAsJsonAsync(new Uri(server, "api/auth/desktop/login"), request, limit.Token);
            return await ReadAsync(answer, server, before);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested)
        {
            logger.LogWarning("The server did not answer a sign-in within {Limit}.", Limit);
            return SignInResult.NoAnswer();
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
        {
            // The second one is the pool's, when nobody takes the connection (see ConnectionPool).
            logger.LogWarning(exception, "The server was not reached for a sign-in.");
            return SignInResult.NotReached(exception.InnerException is CertificateNotTrustedException ? DesktopTexts.CertificateNotTrusted : DesktopTexts.ServerNotReached);
        }
    }

    private async Task<SignInResult> ReadAsync(HttpResponseMessage answer, Uri server, int before)
    {
        var body = await ReadBodyAsync(answer);
        // Whatever the server says of the person, it says too what it knows this computer by. That is not for now any more when the computer was forgotten
        // meanwhile.
        var isLate = forgotten != before;
        var kept = isLate || body?.DeviceToken is not { Length: > 0 } token || await WriteComputerAsync(server, token, before);
        var outcome = await LoginAnswer.OutcomeAsync(answer);
        if (outcome != LoginOutcome.Succeeded)
        {
            return SignInResult.Refused(outcome, computerNotKept: !kept);
        }

        if (body is not { AccessToken: { Length: > 0 } accessToken, User: { } user })
        {
            logger.LogWarning("The answer to a sign-in is not the server's.");
            return SignInResult.Refused(LoginOutcome.Failed, computerNotKept: !kept);
        }

        settings.Remember(user.UserName);
        return SignInResult.SignedIn(new DesktopSession(server, accessToken, user, pool, ui, clock, sessionLogger), computerNotKept: !kept);
    }

    /// <summary>Null for what is no answer of our server: a proxy or a guest network answers in its own way.</summary>
    private static async Task<AnswerBody?> ReadBodyAsync(HttpResponseMessage answer)
    {
        try
        {
            return JsonSerializer.Deserialize<AnswerBody>(await answer.Content.ReadAsByteArrayAsync(), JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<bool> WriteComputerAsync(Uri server, string token, int before)
    {
        try
        {
            await Task.Run(() => computer.Write(server, token));
            if (forgotten != before)
            {
                computer.Forget(); // Somebody asked for that while it was being written.
            }

            return true;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The token of this computer cannot be written.");
            return false;
        }
    }

    /// <summary>
    /// What is read of any answer: the members of <see cref="DesktopLoginResponse"/>, of which a refusal has <see cref="LoginProblem.DeviceToken"/>
    /// alone. No record, for what it holds.
    /// </summary>
    private sealed class AnswerBody
    {
        public string? AccessToken { get; init; }

        public string? DeviceToken { get; init; }

        public CurrentUserResponse? User { get; init; }
    }
}
