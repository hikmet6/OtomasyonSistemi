using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.Desktop.Tests.Core;

/// <summary>What the server was asked, as it stood in the request.</summary>
internal sealed record Asked(HttpMethod Method, string Path, string? Authorization, string? Agent, string Body);

/// <summary>
/// The server as far as the core asks it, in place of the program's sockets. It answers a sign-in with a session of its own for each, a sign-out with
/// 204 and everything else with an empty list, unless the test says otherwise.
/// </summary>
internal sealed class FakeServer : HttpMessageHandler
{
    public const string LoginPath = "/api/auth/desktop/login";

    public const string LogoutPath = "/api/auth/desktop/logout";

    public static readonly Uri Address = new("https://sunucu.ornek/");

    private readonly Lock gate = new();
    private readonly List<Asked> asked = [];
    private int sessions;

    /// <summary>The test's own answer; null leaves the request to the server's usual one.</summary>
    public Func<Asked, CancellationToken, Task<HttpResponseMessage?>>? Answer { get; set; }

    /// <summary>Who signs in under a name; anybody, with no permission, unless the test says otherwise.</summary>
    public Dictionary<string, CurrentUserResponse> People { get; } = new(StringComparer.OrdinalIgnoreCase);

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

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        var what = new Asked(
            request.Method,
            request.RequestUri!.PathAndQuery,
            request.Headers.Authorization?.ToString(),
            request.Headers.TryGetValues("User-Agent", out var agent) ? string.Join(" ", agent) : null,
            body);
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
        switch (what.Path)
        {
            case LoginPath:
                var login = System.Text.Json.JsonSerializer.Deserialize<DesktopLoginRequest>(what.Body, System.Text.Json.JsonSerializerOptions.Web)!;
                if (!People.TryGetValue(login.UserName, out var person))
                {
                    People[login.UserName] = person = Person(login.UserName);
                }

                return Json(new DesktopLoginResponse(TokenOf(Interlocked.Increment(ref sessions)), "GIZLI-CIHAZ", person));
            case LogoutPath:
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            default:
                return Json(Array.Empty<object>());
        }
    }
}
