using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Otomasyon.Desktop.Tests.Update;

/// <summary>A server on this computer with files under <c>/masaustu/</c>. Sockets and nothing above them, so it can also break off or fall silent.</summary>
internal sealed class FeedServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

    public FeedServer()
    {
        _listener.Start();
        _ = AcceptAsync();
    }

    public Uri Address => new($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/");

    /// <summary>The files by name.</summary>
    public ConcurrentDictionary<string, byte[]> Files { get; } = new();

    /// <summary>The names that were asked for, in their order.</summary>
    public ConcurrentQueue<string> Requests { get; } = new();

    /// <summary>Runs before an answer. Returns true when it gave one itself.</summary>
    public Func<string, NetworkStream, Task<bool>> Before { get; set; } = (_, _) => Task.FromResult(false);

    public static async Task WriteHeadAsync(NetworkStream to, string status, params string[] headers) =>
        await to.WriteAsync(Encoding.ASCII.GetBytes(string.Join("\r\n", [$"HTTP/1.1 {status}", "Connection: close", .. headers, "", ""])));

    public void Dispose() => _listener.Dispose();

    private async Task AcceptAsync()
    {
        while (true)
        {
            try
            {
                _ = AnswerAsync(await _listener.AcceptTcpClientAsync());
            }
            catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
            {
                return;
            }
        }
    }

    private async Task AnswerAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                var path = (await reader.ReadLineAsync())!.Split(' ')[1];
                while (await reader.ReadLineAsync() is { Length: > 0 })
                {
                }

                var name = path.StartsWith("/masaustu/", StringComparison.Ordinal) ? path["/masaustu/".Length..] : path;
                Requests.Enqueue(name);
                if (await Before(name, stream))
                {
                    return;
                }

                if (!Files.TryGetValue(name, out var content))
                {
                    await WriteHeadAsync(stream, "404 Not Found", "Content-Length: 0");
                    return;
                }

                await WriteHeadAsync(stream, "200 OK", $"Content-Length: {content.Length}");
                await stream.WriteAsync(content);
            }
            catch (IOException)
            {
                // The program hung up first.
            }
        }
    }
}
