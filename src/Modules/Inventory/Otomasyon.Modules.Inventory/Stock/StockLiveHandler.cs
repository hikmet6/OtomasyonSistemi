using Microsoft.Extensions.Logging;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>
/// Tells the open screens a posting committed (issue 17, K3): one Stock signal with the movement's products, shelves and
/// location, the movement as its document. A posting that changed what orders have allocated, or an order's state, also
/// sends their topic (T2-03, K19); one that changed what lies in Gelenler that of putaway, for who shelves and does not see stock
/// (T2-13). The opening balance import is paced as bulk; a failing publisher is logged and
/// the posting stands.
/// </summary>
internal sealed partial class StockLiveHandler(ILiveSignals live, ILogger<StockLiveHandler> logger) : IStockPostedHandler
{
    public Task HandleAsync(StockPostedEvent posted, CancellationToken cancellationToken)
    {
        var pace = posted.Kind == MovementKind.OpeningBalance ? LivePace.Bulk : LivePace.Normal;
        try
        {
            live.Publish(new LiveSignal(LiveTopic.Stock, posted.ProductIds, posted.BinIds, posted.BranchIds, posted.MovementId), pace);
            if (posted.IncomingBranchIds.Count > 0)
            {
                live.Publish(new LiveSignal(LiveTopic.Putaway, [], [], posted.IncomingBranchIds), pace);
            }

            if (posted.AllocationsChanged)
            {
                live.Publish(new LiveSignal(LiveTopic.Reservations, posted.ProductIds, [], [.. posted.BranchIds.Union(posted.OrderBranchIds)]));
            }
        }
        catch (Exception exception) // A live signal never undoes a committed posting.
        {
            PublishFailed(logger, exception, posted.MovementId);
        }

        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The live stock signal of movement {MovementId} was not published.")]
    private static partial void PublishFailed(ILogger logger, Exception exception, Guid movementId);
}
