using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The desktop app as the server sees it (ADR 0004): its session's token in the <c>Authorization</c> header, its device token in the
/// body of the sign-in, and no cookies. Every answer to it is checked for setting none. Each instance is one installed app.
/// </summary>
internal sealed class DesktopClient : IDisposable
{
    public const string Agent = "Otomasyon-Masaustu/2027.101.903 (Windows 10.0.19045; MAGAZA-PC)";

    public const string LoginPath = "/api/auth/desktop/login";

    public const string LogoutPath = "/api/auth/desktop/logout";

    private readonly HttpClient http;

    public DesktopClient(OtomasyonApiFactory factory) => http = factory.CreateDefaultClient(new Uri("https://localhost"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>What the app keeps for its next sign-in; taken over from every answer that has one.</summary>
    public string? DeviceToken { get; set; }

    /// <summary>The token of the session; taken over from a sign-in.</summary>
    public string? AccessToken { get; set; }

    /// <summary>The address the server sees the app connecting from (see <see cref="TestRemoteIpStartupFilter"/>).</summary>
    public string? RemoteIp { get; set; }

    /// <summary>Cookies a request of the app brings along all the same.</summary>
    public string? Cookies { get; set; }

    /// <summary>A sign-in, without the header of a session the app may still have.</summary>
    public async Task<HttpResponseMessage> LoginAsync(string userName, string password)
    {
        AccessToken = null;
        var response = await PostAsJsonAsync(LoginPath, new DesktopLoginRequest(userName, password, DeviceToken));
        if (response.StatusCode == HttpStatusCode.OK)
        {
            // As text, which the test can read again.
            var answer = JsonSerializer.Deserialize<DesktopLoginResponse>(await response.Content.ReadAsStringAsync(Ct), JsonSerializerOptions.Web)!;
            (AccessToken, DeviceToken) = (answer.AccessToken, answer.DeviceToken);
        }
        else if (await MemberAsync(response, LoginProblem.DeviceToken) is { } given)
        {
            DeviceToken = given;
        }

        return response;
    }

    public Task<HttpResponseMessage> LogoutAsync() => SendAsync(new HttpRequestMessage(HttpMethod.Post, LogoutPath));

    public Task<HttpResponseMessage> GetAsync(string path) => SendAsync(new HttpRequestMessage(HttpMethod.Get, path));

    public async Task<T> GetFromJsonAsync<T>(string path)
    {
        using var response = await GetAsync(path);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    public Task<HttpResponseMessage> PostAsJsonAsync<T>(string path, T body) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) });

    /// <summary>The status the session gets when it asks who it is.</summary>
    public async Task<HttpStatusCode> MeAsync()
    {
        using var me = await GetAsync("/api/auth/me");
        return me.StatusCode;
    }

    public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
    {
        if (AccessToken is not null && !request.Headers.Contains("Authorization"))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", AccessToken);
        }

        request.Headers.TryAddWithoutValidation("User-Agent", Agent);
        if (RemoteIp is not null)
        {
            request.Headers.Add(TestRemoteIpStartupFilter.Header, RemoteIp);
        }

        if (Cookies is not null)
        {
            request.Headers.Add("Cookie", Cookies);
        }

        var response = await http.SendAsync(request, Ct);
        Assert.False(response.Headers.Contains("Set-Cookie"), $"{request.Method} {request.RequestUri} set a cookie for the desktop app.");
        return response;
    }

    public void Dispose() => http.Dispose();

    /// <summary>A text member of a problem answer; null when it has none or the answer is no JSON.</summary>
    public static async Task<string?> MemberAsync(HttpResponseMessage response, string name)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        if (!body.StartsWith('{'))
        {
            return null;
        }

        using var json = JsonDocument.Parse(body);
        return json.RootElement.TryGetProperty(name, out var member) ? member.GetString() : null;
    }
}

/// <summary>The steps of an app on its way in.</summary>
internal static class DesktopDevices
{
    public const string Password = TestUsers.Password;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>An app the user signed in with, waiting for approval.</summary>
    public static async Task<(DesktopClient App, Guid DeviceId)> WaitingAsync(OtomasyonApiFactory factory, BrowserClient admin, string userName)
    {
        var app = new DesktopClient(factory);
        using var waiting = await app.LoginAsync(userName, Password);
        Assert.Equal(HttpStatusCode.Forbidden, waiting.StatusCode);
        return (app, (await OfAsync(admin, userName)).Id);
    }

    /// <summary>An app signed in on its own approved device, open to everyone unless <paramref name="allowedUserIds"/>.</summary>
    public static async Task<(DesktopClient App, Guid DeviceId)> SignedInAsync(
        OtomasyonApiFactory factory, BrowserClient admin, string userName, IReadOnlyList<Guid>? allowedUserIds = null)
    {
        var (app, deviceId) = await WaitingAsync(factory, admin, userName);
        await LiveDevices.ApproveAsync(admin, deviceId, Channels.DesktopApp, allowedUserIds);
        using var login = await app.LoginAsync(userName, Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (app, deviceId);
    }

    /// <summary>The one device of the desktop app the user registered.</summary>
    public static async Task<RegisteredDeviceSummary> OfAsync(BrowserClient admin, string userName) =>
        Assert.Single(
            await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices"),
            d => d.Kind == Channels.DesktopApp && d.RequestedBy?.UserName == userName);

    /// <summary>Runs SQL against the factory's database and returns the first column of the first row, or 0.</summary>
    public static async Task<int> SqlAsync(OtomasyonApiFactory factory, string sql)
    {
        await using var connection = new SqlConnection(factory.DatabaseConnection);
        await connection.OpenAsync(Ct);
        await using var command = new SqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(Ct) is int value ? value : 0;
    }

    public static Task<int> SessionsOfAsync(OtomasyonApiFactory factory, Guid userId) =>
        SqlAsync(factory, $"SELECT COUNT(*) FROM [identity].[DesktopSessions] WHERE [UserId] = '{userId}'");

    /// <summary>Lets the user's sessions run out, and nobody else's.</summary>
    public static Task RunOutAsync(OtomasyonApiFactory factory, Guid userId) =>
        SqlAsync(factory, $"UPDATE [identity].[DesktopSessions] SET [ExpiresAt] = DATEADD(second, -1, SYSUTCDATETIME()) WHERE [UserId] = '{userId}'");

    /// <summary>How many requests to the factory's database wait at this moment for a lock somebody else holds.</summary>
    public static Task<int> HeldUpAsync(OtomasyonApiFactory factory) =>
        SqlAsync(factory, "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE database_id = DB_ID() AND blocking_session_id <> 0");
}

/// <summary>The real devices, on a clock a test can move, with what the application logs kept.</summary>
public class DesktopApiFactory : DeviceFlowApiFactory
{
    private readonly CapturingLoggerProvider logs = new();

    internal ShiftedClock Clock { get; } = new();

    public IReadOnlyList<string> Lines => logs.Lines;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(Clock));
            services.AddSingleton<ILoggerProvider>(logs);
        });
    }
}
