using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>The notifications of urgent orders (T2-13): the order's location is told of the order, a depot of what it is asked for.</summary>
internal sealed partial class CustomerOrderService
{
    /// <summary>The order became urgent; its row is new or locked.</summary>
    private Task TellUrgentAsync(CustomerOrder order, CancellationToken cancellationToken) =>
        notifications.AddNextAsync(NotificationKind.UrgentOrder, order.BranchId, new DocumentRef(DocumentKind.CustomerOrder, order.Id), cancellationToken);

    /// <summary>An urgent order asks the location for goods by this transfer; the order's row is new or locked, which holds its transfers' notifications too.</summary>
    private Task TellUrgentRequestAsync(Guid transferId, Guid sourceBranchId, CancellationToken cancellationToken) =>
        notifications.AddNextAsync(NotificationKind.UrgentOrder, sourceBranchId, new DocumentRef(DocumentKind.Transfer, transferId), cancellationToken);

    /// <summary>
    /// An order that stood already became urgent: every depot that still prepares goods for it is told as well, also one that
    /// has picked all it was asked for, because a pick can be undone.
    /// </summary>
    private async Task TellRaisedAsync(CustomerOrder order, CancellationToken cancellationToken)
    {
        await TellUrgentAsync(order, cancellationToken);
        var preparing = await db.Transfers.AsNoTracking()
            .Where(t => t.OrderId == order.Id && t.Status == TransferStatus.Preparing)
            .Select(t => new { t.Id, t.SourceBranchId })
            .ToListAsync(cancellationToken);
        foreach (var transfer in preparing)
        {
            await TellUrgentRequestAsync(transfer.Id, transfer.SourceBranchId, cancellationToken);
        }
    }
}
