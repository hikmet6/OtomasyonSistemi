using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Otomasyon.Desktop.Core.Sessions;

/// <summary>Whether our server answers at an address. Asked before the program works with one that somebody typed.</summary>
public sealed class ServerCheck
{
    /// <summary>A server that is there answers this at once. What takes long is a name or a computer that is not there.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);

    /// <summary>Far more than our answer has; what else may stand at an address can send without end.</summary>
    private const int MostBytes = 4096;

    private readonly ConnectionPool pool;
    private readonly TimeProvider clock;
    private readonly ILogger logger;

    internal ServerCheck(ConnectionPool pool, TimeProvider clock, ILogger<ServerCheck> logger)
    {
        this.pool = pool;
        this.clock = clock;
        this.logger = logger;
    }

    /// <returns>In Turkish, why the program cannot work with what is at the address; null when it is our server.</returns>
    public async Task<string?> ProblemAtAsync(Uri address)
    {
        using var http = new HttpClient(pool.CreateHandler()) { MaxResponseContentBufferSize = MostBytes };
        using var limit = new CancellationTokenSource(Limit, clock);
        try
        {
            using var answer = await http.GetAsync(new Uri(address, "api/health"), limit.Token);
            var problem = await ProblemInAsync(answer);
            if (problem is not null)
            {
                logger.LogWarning("The answer of {Address} is not our server's: status {Status}.", address, (int)answer.StatusCode);
            }

            return problem;
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested)
        {
            logger.LogWarning("{Address} did not answer within {Limit}.", address, Limit);
            return DesktopTexts.ServerNotReached;
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
        {
            // The second one is the pool's, when nobody takes the connection (see ConnectionPool).
            logger.LogWarning(exception, "{Address} was not reached, or not as our server.", address);
            return ProblemOf(exception);
        }
    }

    private static async Task<string?> ProblemInAsync(HttpResponseMessage answer) => answer.StatusCode switch
    {
        HttpStatusCode.OK => SaysThatItIsWell(await answer.Content.ReadAsByteArrayAsync()) ? null : DesktopTexts.OtherServer,
        // What stands before the server on its own computer answers for it while it is down.
        HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout => DesktopTexts.ServerNotReached,
        _ => DesktopTexts.OtherServer,
    };

    private static bool SaysThatItIsWell(byte[] body)
    {
        try
        {
            using var answer = JsonDocument.Parse(body);
            return answer.RootElement.ValueKind == JsonValueKind.Object
                && answer.RootElement.TryGetProperty("status", out var status)
                && status.ValueKind == JsonValueKind.String
                && status.ValueEquals("ok");
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string ProblemOf(Exception exception) => exception switch
    {
        HttpRequestException { InnerException: CertificateNotTrustedException } => DesktopTexts.CertificateNotTrusted,
        // Somebody took the connection and spoke something else, or more than our server ever says.
        HttpRequestException
        {
            HttpRequestError: HttpRequestError.SecureConnectionError or HttpRequestError.InvalidResponse
                or HttpRequestError.ResponseEnded or HttpRequestError.ConfigurationLimitExceeded,
        } => DesktopTexts.OtherServer,
        _ => DesktopTexts.ServerNotReached,
    };
}
