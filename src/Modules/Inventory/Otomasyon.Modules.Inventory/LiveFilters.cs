using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Inventory;

/// <summary>
/// Live signals of the count and reservation endpoints (issue 17, K3, K14): after a successful (2xx) answer only, so a
/// refused or failed request sends nothing; the document is the route's id, or the one the answer opened. A replay
/// answered again also signals, which is harmless (the screen reads the same data). Publishing never throws.
/// </summary>
internal static partial class LiveFilters
{
    public static TBuilder PublishesLive<TBuilder>(this TBuilder builder, LiveTopic topic)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            if (!HttpMethods.IsGet(context.HttpContext.Request.Method) && result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 })
            {
                Publish(context.HttpContext, new LiveSignal(topic, [], [], [], DocumentOf(context.HttpContext, result)));
            }

            return result;
        });

    private static Guid? DocumentOf(HttpContext http, object? result) =>
        http.Request.RouteValues.TryGetValue("id", out var id) && Guid.TryParse(id?.ToString(), out var routed) ? routed
        : result switch
        {
            IValueHttpResult { Value: ReservationOperationResult opened } => opened.Reservation.Header.Id,
            IValueHttpResult { Value: CountDetail started } => started.Header.Id,
            IValueHttpResult { Value: ReceiptDetail opened } => opened.Id,
            IValueHttpResult { Value: PutawayDetail list } => list.Header.Id,
            _ => null,
        };

    /// <summary>Publishes a signal of an endpoint that wrote something a filter cannot see; never throws.</summary>
    public static void Publish(HttpContext http, LiveSignal signal)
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
