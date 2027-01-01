using System.Net;
using System.Net.Security;

namespace Otomasyon.Desktop.Core.Sessions;

/// <summary>
/// The program's connections to the server, one pool for everybody at this computer. It keeps no cookies, so nothing of one person's session can
/// travel with another's request: whose request it is stands in the header that <see cref="DesktopSession"/> adds.
/// </summary>
public sealed class ConnectionPool : IDisposable
{
    private readonly HttpMessageInvoker sockets;

    public ConnectionPool(string userAgent)
        : this(userAgent, Sockets())
    {
    }

    internal ConnectionPool(string userAgent, HttpMessageHandler sockets)
    {
        UserAgent = userAgent;
        this.sockets = new HttpMessageInvoker(sockets);
    }

    public string UserAgent { get; }

    public void Dispose() => sockets.Dispose();

    /// <summary>A way into the pool. Whoever gets it may dispose it, as <see cref="HttpClient"/> and the live connection do with theirs; the pool stays.</summary>
    internal HttpMessageHandler CreateHandler() => new Way(this);

    internal static SocketsHttpHandler Sockets() => new()
    {
        UseCookies = false,
        // The server sends nobody elsewhere. A network that does (the sign-in page of a guest network) is not followed.
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        // The program runs for days, and the server may move to another address: a new connection asks for it again.
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        // The usual check and nothing besides: what .NET finds wrong is refused. But its own refusal differs from other faults of a connection only in
        // the text of a message, and a person has to be told something else.
        SslOptions = { RemoteCertificateValidationCallback = (_, _, _, errors) => errors == SslPolicyErrors.None ? true : throw new CertificateNotTrustedException(errors) },
    };

    private sealed class Way(ConnectionPool pool) : HttpMessageHandler
    {
        private const string Header = "User-Agent";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // In place of any other: the client of the live connection has a name of its own.
            request.Headers.Remove(Header);
            request.Headers.TryAddWithoutValidation(Header, pool.UserAgent);
            return pool.sockets.SendAsync(request, cancellationToken);
        }
    }
}
