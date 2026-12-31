using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Crm;

/// <summary>
/// Live signals of the module's endpoints (issue 17, K3): after a successful (2xx) answer of a request that is not a read, with
/// the route's id as the document. Publishing never throws.
/// </summary>
internal static partial class LiveFilters
{
    public static TBuilder PublishesLive<TBuilder>(this TBuilder builder, LiveTopic topic)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            var http = context.HttpContext;
            if (!HttpMethods.IsGet(http.Request.Method) && result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 })
            {
                Guid? document = Guid.TryParse(http.Request.RouteValues["id"]?.ToString(), out var routed) ? routed : null;
                Publish(http, new LiveSignal(topic, [], [], [], document));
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
