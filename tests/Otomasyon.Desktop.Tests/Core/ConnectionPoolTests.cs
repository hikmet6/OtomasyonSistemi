using System.IO.Compression;
using System.Net;
using System.Text;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Core.Sessions;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Http;

namespace Otomasyon.Desktop.Tests.Core;

/// <summary>The program's own connections, against a server on this computer.</summary>
public sealed class ConnectionPoolTests
{
    private const string Agent = "Otomasyon-Masaustu/1.2.3 (Windows 10.0.19045; MAGAZA-PC)";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task It_keeps_no_cookie_and_names_the_program()
    {
        using var server = new LoopbackServer(_ => LoopbackServer.Ok("tamam", "Set-Cookie: kimlik=baskasinin; Path=/"));
        using var pool = new ConnectionPool(Agent);
        using var http = new HttpClient(pool.CreateHandler()) { BaseAddress = server.Address };

        await http.GetStringAsync("bir", Ct);
        await http.GetStringAsync("iki", Ct);

        Assert.Equal(2, server.Heads.Count);
        Assert.All(server.Heads, head => Assert.DoesNotContain("Cookie", head, StringComparison.OrdinalIgnoreCase));
        Assert.All(server.Heads, head => Assert.Contains($"User-Agent: {Agent}\r\n", head, StringComparison.Ordinal));
    }

    [Fact]
    public async Task It_follows_nobody_to_another_address()
    {
        using var elsewhere = new LoopbackServer(_ => LoopbackServer.Ok("baska sunucu"));
        using var server = new LoopbackServer(_ => Encoding.ASCII.GetBytes($"HTTP/1.1 302 Found\r\nLocation: {elsewhere.Address}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
        using var pool = new ConnectionPool(Agent);
        using var http = new HttpClient(pool.CreateHandler()) { BaseAddress = server.Address };

        using var answer = await http.GetAsync("bir", Ct);

        Assert.Equal(HttpStatusCode.Found, answer.StatusCode);
        Assert.Empty(elsewhere.Heads);
    }

    [Fact]
    public async Task It_asks_for_a_packed_answer_and_unpacks_it()
    {
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionMode.Compress, leaveOpen: true))
        {
            gzip.Write("açık metin"u8);
        }

        using var server = new LoopbackServer(_ => LoopbackServer.Ok(packed.ToArray(), "Content-Encoding: gzip"));
        using var pool = new ConnectionPool(Agent);
        using var http = new HttpClient(pool.CreateHandler()) { BaseAddress = server.Address };

        Assert.Equal("açık metin", await http.GetStringAsync("bir", Ct));
        Assert.Contains("gzip", Assert.Single(server.Heads), StringComparison.Ordinal);
    }

    [Fact]
    public void It_gives_up_a_connection_after_fifteen_seconds_and_asks_for_the_address_anew_every_few_minutes()
    {
        using var sockets = ConnectionPool.Sockets();

        Assert.Equal(TimeSpan.FromSeconds(15), sockets.ConnectTimeout);
        Assert.InRange(sockets.PooledConnectionLifetime, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(10));
    }

    [Fact]
    public async Task Whoever_got_a_way_into_it_cannot_close_it_for_the_others()
    {
        using var server = new LoopbackServer(_ => LoopbackServer.Ok("tamam"));
        using var pool = new ConnectionPool(Agent);

        new HttpClient(pool.CreateHandler()).Dispose();
        using var http = new HttpClient(pool.CreateHandler()) { BaseAddress = server.Address };

        Assert.Equal("tamam", await http.GetStringAsync("bir", Ct));
    }

    [Fact]
    public async Task The_live_connection_shows_the_token_in_the_header_and_never_in_the_address()
    {
        const string Negotiated =
            """{"negotiateVersion":1,"connectionId":"a","connectionToken":"b","availableTransports":[{"transport":"WebSockets","transferFormats":["Text","Binary"]}]}""";
        using var server = new LoopbackServer(_ => LoopbackServer.Ok(Negotiated, "Content-Type: application/json"));
        using var pool = new ConnectionPool(Agent);
        using var ui = new UiPump();
        using var logs = new TestLogs();
        var session = new DesktopSession(
            server.Address, "GIZLI-TOKEN", FakeServer.Person("ayse"), pool, ui, TimeProvider.System, logs.CreateLogger<DesktopSession>());
        await using var live = new SignalRLiveTransport(new Uri(server.Address, LiveWire.Path), (options, _) => session.Identify(options));

        await live.StartAsync();
        // The first asks over the program's pool; the second is the WebSocket, which SignalR opens by itself.
        var negotiation = await server.HeadAsync(head => head.StartsWith("POST", StringComparison.Ordinal), Ct);
        var socket = await server.HeadAsync(head => head.Contains("Upgrade: websocket", StringComparison.OrdinalIgnoreCase), Ct);

        Assert.All([negotiation, socket], head =>
        {
            Assert.Contains("\r\nAuthorization: Bearer GIZLI-TOKEN\r\n", head, StringComparison.Ordinal);
            Assert.Contains($"\r\nUser-Agent: {Agent}\r\n", head, StringComparison.Ordinal);
            Assert.DoesNotContain("GIZLI", head.Split("\r\n")[0], StringComparison.Ordinal);
        });
    }
}
