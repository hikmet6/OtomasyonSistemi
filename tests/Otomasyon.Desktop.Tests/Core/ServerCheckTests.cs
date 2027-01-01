using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Core.Sessions;
using Otomasyon.IntegrationTests;

namespace Otomasyon.Desktop.Tests.Core;

/// <summary>What is told about an address, with the program's real connections wherever the wire decides it.</summary>
public sealed class ServerCheckTests : IDisposable
{
    private const string Agent = "Otomasyon-Masaustu/1.2.3 (Windows 10.0.19045; MAGAZA-PC)";
    private const string NotReached = "Sunucuya ulaşılamadı. Bağlantınızı ve sunucu adresini kontrol edip yeniden deneyin.";
    private const string OtherServer = "Bu adreste Otomasyon sunucusu yok, başka bir şey cevap veriyor. Adresi kontrol edip yeniden deneyin.";

    private const string NotTrusted =
        "Bu adresin güvenlik sertifikasına güvenilmiyor. Adresi ve bilgisayarın tarihini kontrol edin; ikisi de doğruysa yöneticinize haber verin.";

    private readonly TestLogs logs = new();
    private readonly ManualTimeProvider clock = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => logs.Dispose();

    [Fact]
    public async Task Our_server_is_known_by_its_answer_to_one_question_without_a_sign_in()
    {
        using var server = new LoopbackServer(_ => LoopbackServer.Ok("""{"status":"ok"}""", "Content-Type: application/json"));

        Assert.Null(await ProblemAtAsync(server.Address));

        var head = Assert.Single(server.Heads);
        Assert.StartsWith("GET /api/health HTTP/1.1\r\n", head, StringComparison.Ordinal);
        Assert.Contains($"\r\nUser-Agent: {Agent}\r\n", head, StringComparison.Ordinal);
        Assert.DoesNotContain("Authorization", head, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("HTTP/1.1 200 OK", "<html><body>Hoş geldiniz</body></html>")]
    [InlineData("HTTP/1.1 200 OK", """{"status":"down"}""")]
    [InlineData("HTTP/1.1 200 OK", """{"status":1}""")]
    [InlineData("HTTP/1.1 200 OK", """["ok"]""")]
    [InlineData("HTTP/1.1 200 OK", "")]
    [InlineData("HTTP/1.1 404 Not Found", """{"status":"ok"}""")]
    [InlineData("HTTP/1.1 302 Found\r\nLocation: https://giris.misafir.ornek/", "")]
    [InlineData("HTTP/1.1 401 Unauthorized", "")]
    [InlineData("HTTP/1.1 500 Internal Server Error", "")]
    [InlineData("SSH-2.0-OpenSSH_9.6", "")]
    public async Task Whatever_else_answers_there_is_called_something_else(string head, string body)
    {
        using var server = new LoopbackServer(_ => Answer(head, body));

        Assert.Equal(OtherServer, await ProblemAtAsync(server.Address));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5000)]
    public async Task So_is_one_that_closes_without_a_word_and_one_that_says_far_too_much(int length)
    {
        using var server = new LoopbackServer(_ => length == 0 ? [] : LoopbackServer.Ok($$"""{"status":"ok","more":"{{new string('a', length)}}"}"""));

        Assert.Equal(OtherServer, await ProblemAtAsync(server.Address));
    }

    [Theory]
    [InlineData("HTTP/1.1 502 Bad Gateway")]
    [InlineData("HTTP/1.1 503 Service Unavailable")]
    [InlineData("HTTP/1.1 504 Gateway Timeout")]
    public async Task What_answers_in_the_place_of_a_server_that_is_down_is_not_the_wrong_address(string head)
    {
        using var server = new LoopbackServer(_ => Answer(head, "<html></html>"));

        Assert.Equal(NotReached, await ProblemAtAsync(server.Address));
    }

    [Fact]
    public async Task Where_nobody_listens_the_server_is_not_reached()
    {
        Uri gone;
        using (var server = new LoopbackServer(_ => []))
        {
            gone = server.Address;
        }

        Assert.Equal(NotReached, await ProblemAtAsync(gone));
    }

    [Fact]
    public async Task Nor_is_a_name_nobody_has()
    {
        using var pool = new ConnectionPool(Agent, new Failing(new HttpRequestException(HttpRequestError.NameResolutionError)));

        Assert.Equal(NotReached, await Check(pool).ProblemAtAsync(FakeServer.Address));
    }

    [Fact]
    public async Task One_that_never_answers_is_given_up_after_fifteen_seconds()
    {
        var asked = new TaskCompletionSource();
        using var server = new FakeServer
        {
            Answer = async (_, cancelled) =>
            {
                asked.SetResult();
                await Task.Delay(Timeout.Infinite, cancelled);
                return null;
            },
        };
        using var pool = new ConnectionPool(Agent, server);

        var problem = Check(pool).ProblemAtAsync(FakeServer.Address);
        await asked.Task.WaitAsync(Ct);
        clock.Advance(TimeSpan.FromSeconds(14.9));
        Assert.False(problem.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(0.1));

        Assert.Equal(NotReached, await problem.WaitAsync(TimeSpan.FromSeconds(20), Ct));
    }

    [Fact]
    public async Task A_certificate_nobody_here_trusts_is_told_apart_and_such_a_server_is_told_nothing()
    {
        using var certificate = SelfSigned();
        using var server = new LoopbackServer(_ => LoopbackServer.Ok("""{"status":"ok"}"""), certificate);

        Assert.Equal(NotTrusted, await ProblemAtAsync(server.Address));
        Assert.Empty(server.Heads);
    }

    /// <summary>A web server at the address that speaks plain http: the connection fails where one with a bad certificate does, and is no such thing.</summary>
    [Fact]
    public async Task What_speaks_no_https_has_no_bad_certificate()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var answering = AnswerAsync();

        Assert.Equal(OtherServer, await ProblemAtAsync(new Uri($"https://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/")));
        await answering;

        async Task AnswerAsync()
        {
            using var client = await listener.AcceptTcpClientAsync(Ct);
            await client.GetStream().ReadAtLeastAsync(new byte[1024], minimumBytes: 1, cancellationToken: Ct);
            await client.GetStream().WriteAsync(Answer("HTTP/1.1 400 Bad Request", ""), Ct);
        }
    }

    /// <summary>Every connection of the program goes through this, the one with the password too.</summary>
    [Fact]
    public void A_certificate_is_taken_only_when_nothing_is_wrong_with_it()
    {
        using var sockets = ConnectionPool.Sockets();
        var trust = sockets.SslOptions.RemoteCertificateValidationCallback!;

        Assert.True(trust(this, null, null, SslPolicyErrors.None));
        Assert.All(
            [SslPolicyErrors.RemoteCertificateChainErrors, SslPolicyErrors.RemoteCertificateNameMismatch, SslPolicyErrors.RemoteCertificateNotAvailable],
            error => Assert.Throws<CertificateNotTrustedException>(() => trust(this, null, null, error)));
    }

    private static byte[] Answer(string head, string body) =>
        Encoding.UTF8.GetBytes($"{head}\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}");

    /// <summary>Windows takes the key of a server only out of its own store: it is in there until the certificate is disposed, and is not installed anywhere.</summary>
    private static X509Certificate2 SelfSigned()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(names.Build());
        using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), password: null);
    }

    private ServerCheck Check(ConnectionPool pool) => new(pool, clock, logs.CreateLogger<ServerCheck>());

    private async Task<string?> ProblemAtAsync(Uri address)
    {
        using var pool = new ConnectionPool(Agent);
        return await Check(pool).ProblemAtAsync(address);
    }

    private sealed class Failing(Exception exception) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => throw exception;
    }
}
