using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Otomasyon.Desktop.Tests.Core;

/// <summary>
/// A server on this computer that the program's real connections reach: for what only the wire shows (which headers leave, what the connections do by
/// themselves). It answers each request with what the test says and ends the connection.
/// </summary>
internal sealed class LoopbackServer : IDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stopping = new();
    private readonly Lock gate = new();
    private readonly List<string> heads = [];
    private readonly Func<string, byte[]> answer;

    /// <param name="answer">From the head of a request to the whole answer as it goes out.</param>
    public LoopbackServer(Func<string, byte[]> answer)
    {
        this.answer = answer;
        listener.Start();
        Address = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/");
        _ = AcceptAsync();
    }

    public Uri Address { get; }

    /// <summary>The request line and the headers of each request.</summary>
    public IReadOnlyList<string> Heads
    {
        get
        {
            lock (gate)
            {
                return [.. heads];
            }
        }
    }

    public static byte[] Ok(string body, params string[] headers) => Ok(Encoding.UTF8.GetBytes(body), headers);

    public static byte[] Ok(byte[] body, params string[] headers) =>
        [.. Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\nConnection: close\r\n{string.Concat(headers.Select(h => h + "\r\n"))}\r\n"), .. body];

    /// <summary>Waits until a request came that matches.</summary>
    public async Task<string> HeadAsync(Func<string, bool> match, CancellationToken cancellationToken)
    {
        while (true)
        {
            if (Heads.FirstOrDefault(match) is { } head)
            {
                return head;
            }

            await Task.Delay(10, cancellationToken);
        }
    }

    public void Dispose()
    {
        stopping.Cancel();
        listener.Stop();
        stopping.Dispose();
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                _ = ServeAsync(await listener.AcceptTcpClientAsync(stopping.Token));
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // The test is over.
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var connection = client;
        try
        {
            var stream = connection.GetStream();
            var head = await ReadHeadAsync(stream);
            lock (gate)
            {
                heads.Add(head);
            }

            await stream.WriteAsync(answer(head), stopping.Token);
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // The program went, or the test is over.
        }
    }

    private async Task<string> ReadHeadAsync(NetworkStream stream)
    {
        var read = new StringBuilder();
        var part = new byte[1];
        while (!read.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            if (await stream.ReadAsync(part, stopping.Token) == 0)
            {
                throw new EndOfStreamException();
            }

            read.Append((char)part[0]);
        }

        return read.ToString();
    }
}
