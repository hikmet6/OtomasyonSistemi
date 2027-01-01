using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Inventory;

/// <summary>
/// Live signals of the count, receipt and putaway endpoints (issue 17, K3, K14): after a successful (2xx) answer only, so a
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

    /// <summary>
    /// Live signals of the order endpoints (T2-03, K19): the orders topic with the document, its products and its location,
    /// and Stock too when the write may have changed what is allocated, since Satılabilir moves without a movement.
    /// </summary>
    /// <param name="builder">The endpoint.</param>
    /// <param name="changesAllocation">Whether the write may change what is allocated.</param>
    /// <param name="closesPickList">The write closes the order's open pick list with it (T2-04, K4): Picking too, with the order.</param>
    public static TBuilder PublishesOrder<TBuilder>(this TBuilder builder, bool changesAllocation = true, bool closesPickList = false)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            var order = result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 } and IValueHttpResult { Value: var value }
                ? value as OrderDetail ?? (value as OrderOperationResult)?.Order
                : null;
            if (order is not null)
            {
                PublishOrder(context.HttpContext, order, changesAllocation, closesPickList);
            }

            return result;
        });

    /// <summary>The signals of <see cref="PublishesOrder"/>, also for an order another module made (<see cref="ICustomerOrders"/>).</summary>
    public static void PublishOrder(HttpContext http, OrderDetail order, bool changesAllocation = true, bool closesPickList = false)
    {
        // The lines are what the order still wants; a product taken off it is in the history only.
        Guid[] products = [.. order.Lines.Select(l => l.ProductId).Union(order.History.Select(h => h.ProductId).OfType<Guid>())];
        Publish(http, new LiveSignal(LiveTopic.Reservations, products, [], [order.Header.BranchId], order.Header.Id));

        if (closesPickList)
        {
            Publish(http, new LiveSignal(LiveTopic.Picking, [], [], [order.Header.BranchId], order.Header.Id));
        }

        // The engine sent Stock for the goods a movement touched; a reservation changes nothing else.
        if (changesAllocation && order.Header.Type == CustomerOrderType.Order)
        {
            Publish(http, new LiveSignal(LiveTopic.Stock, products, [], [order.Header.BranchId]));
        }
    }

    /// <summary>
    /// Live signals of a transfer the order side opened or gave up (T2-08, K10), on top of <see cref="PublishesOrder"/>: the
    /// transfer to both of its ends, and to the sender what changed there: its orders' allocation, Satılabilir and what is to
    /// be picked.
    /// </summary>
    public static TBuilder PublishesFetch<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder => builder.PublishesFetches(written => written.Order.Fetches.Where(f => f.TransferId == written.TransferId));

    /// <summary>
    /// The same after an order was cancelled or its quantities changed (T2-08, K7): for each of its transfers that has not left
    /// or was closed, one of which it may have cut or closed. An order made urgent moves them up in the sender's lists (K10).
    /// </summary>
    public static TBuilder PublishesCutFetches<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.PublishesFetches(written => written.Order.Fetches.Where(f => f.Status is TransferStatus.Preparing or TransferStatus.Cancelled));

    /// <summary>
    /// The same after a delivery that ended the order: nobody waits any more for what other locations still prepare for it, and
    /// their screens say so.
    /// </summary>
    public static TBuilder PublishesUnwantedFetches<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.PublishesFetches(written => written.Order.Fetches.Where(f => !written.Order.Header.IsOpen && f.Status == TransferStatus.Preparing));

    private static TBuilder PublishesFetches<TBuilder>(this TBuilder builder, Func<OrderOperationResult, IEnumerable<OrderFetch>> changed)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            if (result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 } and IValueHttpResult { Value: OrderOperationResult written })
            {
                foreach (var fetch in changed(written))
                {
                    Guid[] products = [.. fetch.Lines.Select(l => l.ProductId)];
                    Publish(context.HttpContext, new LiveSignal(LiveTopic.Transfers, products, [], [fetch.SourceBranchId, written.Order.Header.BranchId], fetch.TransferId));
                    PublishSender(context.HttpContext, products, fetch.SourceBranchId, written.Order.Header.Id);
                    Publish(context.HttpContext, new LiveSignal(LiveTopic.Picking, [], [], [fetch.SourceBranchId], fetch.TransferId));
                }
            }

            return result;
        });

    /// <summary>What changes at the sender with what a bound transfer has allocated there: its orders' allocation and Satılabilir.</summary>
    private static void PublishSender(HttpContext http, Guid[] products, Guid branchId, Guid orderId)
    {
        Publish(http, new LiveSignal(LiveTopic.Reservations, products, [], [branchId], orderId));
        Publish(http, new LiveSignal(LiveTopic.Stock, products, [], [branchId]));
    }

    /// <summary>
    /// Live signals of the pick list endpoints (T2-04, K23): the list, and after a picking its order too, whose goods and
    /// allocation it changed. A transfer (T2-06) hears of every write, at both ends: its page offers a list, or names the open
    /// one. The engine sent Stock with the movement.
    /// </summary>
    public static TBuilder PublishesPicking<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            var value = result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 } ? (result as IValueHttpResult)?.Value : null;
            var picked = value as PickResult;
            if ((picked?.List ?? value as PickListDetail) is { } list)
            {
                var header = list.Header;
                Publish(context.HttpContext, new LiveSignal(LiveTopic.Picking, [], [], [header.BranchId], header.Id));
                Guid[] products = [.. list.Lines.Select(l => l.ProductId).Distinct()];
                if (header.TargetBranchId is { } target)
                {
                    Publish(context.HttpContext, new LiveSignal(LiveTopic.Transfers, products, [], [header.BranchId, target], header.SourceDocument.Id));
                }
                else if (picked is not null)
                {
                    Publish(context.HttpContext, new LiveSignal(LiveTopic.Reservations, products, [], [header.BranchId], header.SourceDocument.Id));
                }
            }

            return result;
        });

    /// <summary>
    /// Live signals of the transfer endpoints (T2-06): the transfer with its products, to both of its ends. The engine sent
    /// Stock with the movement, if there was one.
    /// </summary>
    /// <param name="builder">The endpoint.</param>
    /// <param name="changesPicking">The write closes the transfer's open pick list (K13b), or changes what it still takes: Picking too, with the transfer.</param>
    public static TBuilder PublishesTransfer<TBuilder>(this TBuilder builder, bool changesPicking = false)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            var transfer = result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 } and IValueHttpResult { Value: var value }
                ? value as TransferDetail ?? (value as TransferOperationResult)?.Transfer
                : null;
            if (transfer is not null)
            {
                var header = transfer.Header;
                Publish(context.HttpContext, new LiveSignal(
                    LiveTopic.Transfers, [.. transfer.Lines.Select(l => l.ProductId)], [], [header.SourceBranchId, header.TargetBranchId], header.Id));
                if (changesPicking)
                {
                    Publish(context.HttpContext, new LiveSignal(LiveTopic.Picking, [], [], [header.SourceBranchId], header.Id));
                }

                // Cancelled without a movement, so the engine told nobody: the order waits again (T2-08, K7).
                if (header is { Status: TransferStatus.Cancelled, Order: { } order })
                {
                    Guid[] products = [.. transfer.Lines.Select(l => l.ProductId)];
                    PublishSender(context.HttpContext, products, header.SourceBranchId, order.Id);
                    Publish(context.HttpContext, new LiveSignal(LiveTopic.Reservations, products, [], [header.TargetBranchId], order.Id));
                }
            }

            return result;
        });

    /// <summary>
    /// Live signals of a distribution list made or closed (T2-09, K7): the orders of its location, whose Gidecekler name the list; the
    /// document is the list.
    /// </summary>
    public static TBuilder PublishesDistributionList<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            if (result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 } and IValueHttpResult { Value: DistributionListDetail { Header: var list } })
            {
                Publish(context.HttpContext, new LiveSignal(LiveTopic.Reservations, [], [], [list.BranchId], list.Id));
            }

            return result;
        });

    /// <summary>
    /// Live signals of a "Bulunamadı" mark and its withdrawal (T2-05, K13): the location's pick lists, none of them by name,
    /// since every list there may be sent to another shelf now; and the counts, whose tasks changed.
    /// </summary>
    public static TBuilder PublishesShelfMiss<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            if (result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 } and IValueHttpResult { Value: PickListDetail list })
            {
                Publish(context.HttpContext, new LiveSignal(LiveTopic.Picking, [], [], [list.Header.BranchId]));
                Publish(context.HttpContext, new LiveSignal(LiveTopic.Counts, [], [], [list.Header.BranchId]));
            }

            return result;
        });

    /// <summary>Live signals of a full count begun or ended (T2-10): the counts of its location; the document is the full count.</summary>
    public static TBuilder PublishesCountRound<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            if (result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 } and IValueHttpResult { Value: CountRoundDetail { Header: var round } })
            {
                Publish(context.HttpContext, new LiveSignal(LiveTopic.Counts, [], [], [round.BranchId], round.Id));
            }

            return result;
        });

    /// <summary>
    /// A count, or a shelf made inactive, closed the shelf's count task (T2-05, K5, K6): its location's counts, and its pick
    /// lists, which are sent to that shelf again; who picks need not see the counts. Nothing when no task was closed.
    /// </summary>
    public static void PublishClosedTask(HttpContext http, Guid? closedAt)
    {
        if (closedAt is { } branchId)
        {
            Publish(http, new LiveSignal(LiveTopic.Counts, [], [], [branchId]));
            Publish(http, new LiveSignal(LiveTopic.Picking, [], [], [branchId]));
        }
    }

    private static Guid? DocumentOf(HttpContext http, object? result) =>
        http.Request.RouteValues.TryGetValue("id", out var id) && Guid.TryParse(id?.ToString(), out var routed) ? routed
        : result switch
        {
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
