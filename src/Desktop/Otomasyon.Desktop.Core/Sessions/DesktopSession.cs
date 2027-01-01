using System.Net.Http.Headers;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.Extensions.Logging;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Http;

namespace Otomasyon.Desktop.Core.Sessions;

/// <summary>
/// One sign-in of one person (ADR 0034). Its token is in this file and in memory only, and leaves in the header of what this session asks its own
/// server; a plain class and no record, whose text would show it.
/// <para>
/// Whatever ends a session ends this one alone: an answer that comes late for an old token says nothing about the session that was opened after it.
/// </para>
/// </summary>
public sealed class DesktopSession : ISessionEndListener
{
    public static readonly TimeSpan SignOutLimit = TimeSpan.FromSeconds(5);

    private readonly string token;
    private readonly ConnectionPool pool;
    private readonly IUiThread ui;
    private readonly TimeProvider clock;
    private readonly ILogger logger;
    private readonly HttpMessageInvoker http;
    private volatile Stage stage = Stage.Live;
    private Task? closing;

    internal DesktopSession(Uri server, string token, CurrentUserResponse user, ConnectionPool pool, IUiThread ui, TimeProvider clock, ILogger<DesktopSession> logger)
    {
        Server = server;
        User = user;
        this.token = token;
        this.pool = pool;
        this.ui = ui;
        this.clock = clock;
        this.logger = logger;
        http = new HttpMessageInvoker(CreateHandler());
    }

    private enum Stage
    {
        Live,
        Ended,
        Closed,
    }

    /// <summary>The server no longer takes this session: raised once, on the UI thread, and never for a session that was closed here.</summary>
    public event Action? Ended;

    public Uri Server { get; }

    public CurrentUserResponse User { get; }

    public bool IsLive => stage == Stage.Live;

    /// <summary>
    /// Signs out on the server, which deletes the session there; also one the server refused already, since its row may still stand. Never fails: a
    /// server that is not reached lets the session run out by itself.
    /// </summary>
    public Task CloseAsync()
    {
        stage = Stage.Closed;
        return closing ??= SignOutAsync();
    }

    /// <summary>Called on whatever thread an answer came in on, and once for every call that was on its way.</summary>
    void ISessionEndListener.MarkSignedOut() => ui.Post(() =>
    {
        if (stage == Stage.Live)
        {
            stage = Stage.Ended;
            Ended?.Invoke();
        }
    });

    internal Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => http.SendAsync(request, cancellationToken);

    /// <summary>
    /// The live connection in this session's name. What it asks over HTTP goes the way of every other call; a WebSocket it opens by itself, past that
    /// way, with what stands in the options.
    /// </summary>
    internal void Identify(HttpConnectionOptions options)
    {
        options.HttpMessageHandlerFactory = _ => CreateHandler();
        options.AccessTokenProvider = () => Task.FromResult<string?>(token);
        options.Headers["User-Agent"] = pool.UserAgent;
    }

    private SessionExpiryHandler CreateHandler() => new(() => this) { InnerHandler = new Signature(Server, token) { InnerHandler = pool.CreateHandler() } };

    private async Task SignOutAsync()
    {
        using var limit = new CancellationTokenSource(SignOutLimit, clock);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Server, "api/auth/desktop/logout"));
        try
        {
            // The answer is waited for: a connection that is closed right behind the request may never get it to the program on the server.
            using var answer = await http.SendAsync(request, limit.Token);
            answer.EnsureSuccessStatusCode();
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "The server was not told of a sign-out; the session there ends when its hours are over.");
        }
    }

    private sealed class Signature(Uri server, string token) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // A screen can ask for something at any address, and the token is for nobody but the session's own server.
            if (Uri.Compare(server, request.RequestUri, UriComponents.SchemeAndServer, UriFormat.SafeUnescaped, StringComparison.OrdinalIgnoreCase) == 0)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            return base.SendAsync(request, cancellationToken);
        }
    }
}
