using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Identity;

/// <summary>
/// Live signals of the Identity endpoints (issue 17, K3, K6): after a successful (2xx) answer of a request that is not a
/// read. <see cref="LiveTopic.Devices"/> refreshes the Cihazlar screen and the bell; <see cref="LiveTopic.Access"/> never
/// reaches a client, it makes the host check every open live connection again at once (a revoked device, a deactivated
/// user, a reset password or a lost Login permission is cut). The document is the route's id. Publishing never throws.
/// </summary>
internal static partial class LiveFilters
{
    public static TBuilder PublishesLive<TBuilder>(this TBuilder builder, params LiveTopic[] topics)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            var http = context.HttpContext;
            if (!HttpMethods.IsGet(http.Request.Method) && result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 })
            {
                Guid? document = http.Request.RouteValues.TryGetValue("id", out var id) && Guid.TryParse(id?.ToString(), out var routed)
                    ? routed
                    : null;
                foreach (var topic in topics)
                {
                    Publish(http, new LiveSignal(topic, [], [], [], document));
                }
            }

            return result;
        });

    private static void Publish(HttpContext http, LiveSignal signal)
    {
        try
        {
            http.RequestServices.GetRequiredService<ILiveSignals>().Publish(signal);
        }
        catch (Exception exception) // The write is done; a live signal never turns it into a failure.
        {
            PublishFailed(http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(LiveFilters)), exception, signal.Topic);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The live {Topic} signal was not published.")]
    private static partial void PublishFailed(ILogger logger, Exception exception, LiveTopic topic);
}
