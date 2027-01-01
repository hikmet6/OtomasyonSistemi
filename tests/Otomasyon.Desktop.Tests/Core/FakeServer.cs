using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Desktop.Tests.Core;

/// <summary>What the server was asked, as it stood in the request.</summary>
internal sealed record Asked(HttpMethod Method, string Path, string? Authorization, string? Agent, string Body, string Host);

/// <summary>
/// The server as far as the core asks it, in place of the program's sockets. Every sign-in gets a session of its own, which a sign-out ends, and each
/// person has a number of things waiting; a list nobody thought of is empty. The test can answer anything itself.
/// </summary>
internal sealed class FakeServer : HttpMessageHandler
{
    public const string LoginPath = "/api/auth/desktop/login";

    public const string LogoutPath = "/api/auth/desktop/logout";

    public static readonly Uri Address = new("https://sunucu.ornek/");

    public static readonly Guid Branch = Guid.NewGuid();

    private readonly Lock gate = new();
    private readonly List<Asked> asked = [];
    private readonly ConcurrentDictionary<string, string> sessions = [];
    private int signIns;

    /// <summary>The test's own answer; null leaves the request to the server's usual one.</summary>
    public Func<Asked, CancellationToken, Task<HttpResponseMessage?>>? Answer { get; set; }

    /// <summary>Who signs in under a name; anybody, with no permission, unless the test says otherwise.</summary>
    public Dictionary<string, CurrentUserResponse> People { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>By name, how many unread notifications and orders to pick a person has; one of each without an entry.</summary>
    public ConcurrentDictionary<string, int> Waiting { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The tokens of the sessions there are.</summary>
    public IReadOnlyCollection<string> Sessions => [.. sessions.Keys.Order()];

    public IReadOnlyList<Asked> Requests
    {
        get
        {
            lock (gate)
            {
                return [.. asked];
            }
        }
    }

    public IReadOnlyList<Asked> To(string path) => [.. Requests.Where(request => request.Path == path)];

    public static CurrentUserResponse Person(string name, params string[] permissions) => new(Guid.NewGuid(), name, $"Test {name}", [], permissions);

    /// <summary>The token the nth sign-in is answered with: a text no other place may show.</summary>
    public static string TokenOf(int session) => $"GIZLI-OTURUM-{session}";

    public static HttpResponseMessage Json<T>(T body, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = JsonContent.Create(body) };

    public static Task<HttpResponseMessage?> Status(HttpStatusCode status) => Task.FromResult<HttpResponseMessage?>(new HttpResponseMessage(status));

    public void Forget()
    {
        lock (gate)
        {
            asked.Clear();
        }
    }

    /// <summary>An administrator ends a session: from now on its token is refused.</summary>
    public void End(int session) => sessions.TryRemove(TokenOf(session), out _);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        var what = new Asked(
            request.Method,
            request.RequestUri!.PathAndQuery,
            request.Headers.Authorization?.ToString(),
            request.Headers.TryGetValues("User-Agent", out var agent) ? string.Join(" ", agent) : null,
            body,
            request.RequestUri.Host);
        lock (gate)
        {
            asked.Add(what);
        }

        var answer = Answer is { } own && await own(what, cancellationToken) is { } given ? given : Usual(what);
        answer.RequestMessage = request;
        return answer;
    }

    private HttpResponseMessage Usual(Asked what)
    {
        if (what.Path == LoginPath)
        {
            var login = JsonSerializer.Deserialize<DesktopLoginRequest>(what.Body, JsonSerializerOptions.Web)!;
            var person = People.TryGetValue(login.UserName, out var known) ? known : People[login.UserName] = Person(login.UserName);
            var token = TokenOf(Interlocked.Increment(ref signIns));
            sessions[token] = person.UserName;
            return Json(new DesktopLoginResponse(token, "GIZLI-CIHAZ", person));
        }

        var shown = what.Authorization?["Bearer ".Length..] ?? "";
        if (what.Path == LogoutPath)
        {
            sessions.TryRemove(shown, out _);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        if (!sessions.TryGetValue(shown, out var name))
        {
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }

        var waiting = Waiting.GetValueOrDefault(name, 1);
        return what.Path.Split('?')[0] switch
        {
            "/api/devices/current" => Json(new CurrentDeviceResponse(Guid.NewGuid(), "Tezgâh", Channels.DesktopApp, Branch)),
            "/api/stock/branches" => Json<StockBranchSummary[]>([new(Branch, "MAGAZA", "Mağaza")]),
            "/api/notifications/summary" => Json(new NotificationSummary(waiting, waiting)),
            "/api/notifications" => Json(new NotificationPage([], null)),
            "/api/orders/summary" => Json(new OrderSummary(waiting, 0, ToPick: waiting)),
            _ => Json(Array.Empty<object>()),
        };
    }
}
