using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Receiving;
using Otomasyon.Modules.Inventory.Transfers;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Notifications;

/// <summary>
/// The notifications a person sees, how many of them are unread, and reading them (T2-13). Whether one still waits for somebody comes
/// from the conditions of the counters of Bekleyen İşler, so a notification is done when its document leaves that row.
/// </summary>
internal sealed class NotificationReader(
    InventoryDbContext db, StockOperations operations, BinAccess access, IPartyDirectory parties, IBranchDirectory branches, ICurrentUser user, TimeProvider clock)
{
    public const int DefaultTake = 20;

    public const int MaxTake = 50;

    private const int ChunkSize = 1000;

    /// <summary>A notification, whether the person read it and, for every kind but arrived goods, whether its work still waits.</summary>
    private sealed class Row
    {
        public required long Id { get; init; }

        public required NotificationKind Kind { get; init; }

        public required DocumentKind DocumentKind { get; init; }

        public required Guid DocumentId { get; init; }

        public required Guid? MovementId { get; init; }

        public required DateTimeOffset CreatedAt { get; init; }

        public required bool Read { get; init; }

        public required bool Waits { get; init; }
    }

    /// <summary>What a text and a done word need of a document.</summary>
    private sealed record Document(string Code, string? Party, int Products, string DoneText);

    private Guid Me => user.UserId ?? Guid.Empty;

    private async Task<NotificationScope> ScopeAsync(CancellationToken cancellationToken) =>
        await NotificationScope.ReadAsync(operations, await access.ListAsync(cancellationToken), Me, clock.GetUtcNow());

    public async Task<NotificationSummary> SummaryAsync(CancellationToken cancellationToken)
    {
        var rows = Rows((await ScopeAsync(cancellationToken)).Visible(db));
        // One query for the number everybody asks for at every page: arrived goods are looked at only when such a row is unread.
        var counts = await rows
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Newest = g.Max(r => r.Id),
                Unread = g.Count(r => !r.Read && r.Waits),
                Arrivals = g.Count(r => !r.Read && r.Kind == NotificationKind.ArrivedGoods),
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (counts is null)
        {
            return new NotificationSummary(0, 0);
        }

        if (counts.Arrivals == 0)
        {
            return new NotificationSummary(counts.Unread, counts.Newest);
        }

        var arrivals = await rows.Where(r => !r.Read && r.Kind == NotificationKind.ArrivedGoods).ToListAsync(cancellationToken);
        var waiting = await WaitingArrivalsAsync(arrivals, cancellationToken);
        return new NotificationSummary(counts.Unread + arrivals.Count(r => waiting.Contains((r.DocumentId, r.MovementId != null))), counts.Newest);
    }

    public async Task<NotificationPage> PageAsync(long? before, int? take, CancellationToken cancellationToken)
    {
        var size = Math.Clamp(take ?? DefaultTake, 1, MaxTake);
        var visible = (await ScopeAsync(cancellationToken)).Visible(db);
        if (before is { } last)
        {
            visible = visible.Where(n => n.Id < last);
        }

        var rows = await Rows(visible).OrderByDescending(r => r.Id).Take(size + 1).ToListAsync(cancellationToken);
        var more = rows.Count > size;
        rows = [.. rows.Take(size)];
        var waiting = await WaitingArrivalsAsync(rows, cancellationToken);
        var documents = await DocumentsAsync(rows, cancellationToken);
        return new NotificationPage([.. rows.Select(ItemOf)], more ? rows[^1].Id : null);

        NotificationItem ItemOf(Row row)
        {
            var document = documents.GetValueOrDefault(row.Id);
            var waits = row.Waits || (row.Kind == NotificationKind.ArrivedGoods && waiting.Contains((row.DocumentId, row.MovementId != null)));
            return new(
                row.Id, row.Kind, NotificationTexts.Of(row.Kind, row.DocumentKind, row.MovementId != null, document?.Code, document?.Party, document?.Products ?? 0),
                waits ? null : document?.DoneText ?? NotificationTexts.Done, row.CreatedAt, row.Read, row.DocumentKind, row.DocumentId);
        }
    }

    /// <summary>Reads one: whether the person sees it at all, and whether it was unread until now.</summary>
    public async Task<(bool Found, bool Changed)> ReadAsync(long id, CancellationToken cancellationToken)
    {
        var visible = (await ScopeAsync(cancellationToken)).Visible(db);
        return await visible.AnyAsync(n => n.Id == id, cancellationToken) ? (true, await MarkAsync([id], cancellationToken)) : (false, false);
    }

    /// <summary>Reads everything the person sees up to a notification, finished ones too; whether any was unread.</summary>
    public async Task<bool> ReadAllAsync(long upTo, CancellationToken cancellationToken)
    {
        var me = Me;
        IQueryable<NotificationRead> reads = db.NotificationReads;
        var ids = await (await ScopeAsync(cancellationToken)).Visible(db)
            .Where(n => n.Id <= upTo && !reads.Any(r => r.NotificationId == n.Id && r.UserId == me))
            .OrderBy(n => n.Id).Select(n => n.Id).ToListAsync(cancellationToken);
        return await MarkAsync(ids, cancellationToken);
    }

    private async Task<bool> MarkAsync(IReadOnlyList<long> ids, CancellationToken cancellationToken)
    {
        var changed = false;
        foreach (var chunk in ids.Chunk(ChunkSize))
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    changed |= await db.Database.ExecuteSqlRawAsync(
                        """
                        INSERT INTO inventory.NotificationReads (NotificationId, UserId, ReadAt)
                        SELECT n.Id, @me, @now
                        FROM inventory.Notifications n
                        WHERE n.Id IN (SELECT CAST(value AS bigint) FROM OPENJSON(@ids))
                            AND NOT EXISTS (SELECT 1 FROM inventory.NotificationReads r WHERE r.NotificationId = n.Id AND r.UserId = @me)
                        ORDER BY n.Id
                        """,
                        [
                            new SqlParameter("@me", SqlDbType.UniqueIdentifier) { Value = Me },
                            new SqlParameter("@now", SqlDbType.DateTimeOffset) { Value = clock.GetUtcNow() },
                            new SqlParameter("@ids", SqlDbType.NVarChar, -1) { Value = JsonSerializer.Serialize(chunk) },
                        ],
                        cancellationToken) > 0;
                    break;
                }
                catch (SqlException exception) when (SqlErrors.IsUniqueViolation(exception) && attempt < 10)
                {
                    // The same person read one of these on another device at this moment: it is there now, the rest is still to be read.
                }
            }
        }

        return changed;
    }

    private IQueryable<Row> Rows(IQueryable<Notification> visible)
    {
        var me = Me;
        IQueryable<NotificationRead> reads = db.NotificationReads;
        var urgent = db.CustomerOrders.Where(o => o.Type == CustomerOrderType.Order && o.ClosedAt == null && o.CancelledAt == null && o.Priority == OrderPriority.Urgent);
        IQueryable<Transfer> transfers = db.Transfers;
        var requests = TransferQueries.ToPick(db, transfers.Where(t => urgent.Any(o => o.Id == t.OrderId)));
        var incoming = TransferQueries.Incoming(db, transfers);
        var untouched = TransferQueries.Untouched(db);
        var discrepancies = ReceiptService.ToDecide(db, db.GoodsReceipts);
        var counts = db.CountSessions.Where(c => c.Status == CountStatus.PendingApproval);
        return visible.AsNoTracking().Select(n => new Row
        {
            Id = n.Id,
            Kind = n.Kind,
            DocumentKind = n.DocumentKind,
            DocumentId = n.DocumentId,
            MovementId = n.MovementId,
            CreatedAt = n.CreatedAt,
            Read = reads.Any(r => r.NotificationId == n.Id && r.UserId == me),
            Waits = (n.Kind == NotificationKind.UrgentOrder && n.DocumentKind == DocumentKind.CustomerOrder && urgent.Any(o => o.Id == n.DocumentId))
                || (n.Kind == NotificationKind.UrgentOrder && n.DocumentKind == DocumentKind.Transfer && requests.Any(t => t.Id == n.DocumentId))
                || (n.Kind == NotificationKind.IncomingTransfer && incoming.Any(t => t.Id == n.DocumentId) && untouched.Any(m => m.Id == n.MovementId))
                || (n.Kind == NotificationKind.ReceiptDiscrepancy && discrepancies.Any(d => d.ReceiptId == n.DocumentId))
                || (n.Kind == NotificationKind.CountApproval && counts.Any(c => c.Id == n.DocumentId)),
        });
    }

    /// <summary>
    /// The orders of these rows that goods still wait for, by how the goods came: free ones nobody allocated yet, or fetched ones in
    /// Gidecekler for the customer.
    /// </summary>
    private async Task<HashSet<(Guid OrderId, bool Fetched)>> WaitingArrivalsAsync(IEnumerable<Row> rows, CancellationToken cancellationToken)
    {
        var waiting = new HashSet<(Guid, bool)>();
        foreach (var way in rows.Where(r => r.Kind == NotificationKind.ArrivedGoods).GroupBy(r => r.MovementId != null))
        {
            foreach (var ids in way.Select(r => r.DocumentId).Distinct().Chunk(ChunkSize))
            {
                var orders = db.CustomerOrders.AsNoTracking().Where(o => o.ClosedAt == null && ids.Contains(o.Id));
                waiting.UnionWith(way.Key
                    ? (await CustomerOrderService.AwaitingDeliveryAsync(db, orders, cancellationToken)).Select(o => (o.Id, true))
                    : (await OrderWaiting.ReadAsync(db, orders, arrivedOnly: true, cancellationToken)).Select(w => (w.OrderId, false)));
            }
        }

        return waiting;
    }

    /// <summary>The documents of a page by notification; one query for each sort of document on it, one for the names of either sort.</summary>
    private async Task<Dictionary<long, Document>> DocumentsAsync(IReadOnlyList<Row> rows, CancellationToken cancellationToken)
    {
        List<Guid> OfKind(params DocumentKind[] kinds) => [.. rows.Where(r => kinds.Contains(r.DocumentKind)).Select(r => r.DocumentId).Distinct()];
        var (orderIds, transferIds, receiptIds, countIds) = (OfKind(DocumentKind.CustomerOrder), OfKind(DocumentKind.Transfer), OfKind(DocumentKind.GoodsReceipt), OfKind(DocumentKind.CountSession));

        IQueryable<CustomerOrderLine> orderLines = db.OrderLines;
        var orders = orderIds.Count == 0 ? [] : await db.CustomerOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id))
            .Select(o => new { o.Id, o.Code, o.PartyId, o.CancelledAt, o.ClosedAt, o.Priority, Products = orderLines.Count(l => l.OrderId == o.Id && l.Quantity > 0) })
            .ToDictionaryAsync(o => o.Id, cancellationToken);

        IQueryable<TransferLine> transferLines = db.TransferLines;
        var transfers = transferIds.Count == 0 ? [] : await (
            from t in db.Transfers.AsNoTracking()
            where transferIds.Contains(t.Id)
            join o in db.CustomerOrders on t.OrderId equals o.Id into bound
            from order in bound.DefaultIfEmpty()
            select new
            {
                t.Id, t.Code, t.SourceBranchId, t.TargetBranchId, t.Status,
                OrderCancelledAt = order.CancelledAt, OrderClosedAt = order.ClosedAt, OrderPriority = (OrderPriority?)order.Priority,
                Products = transferLines.Count(l => l.TransferId == t.Id && l.Quantity > 0),
            }).ToDictionaryAsync(t => t.Id, cancellationToken);
        List<Guid> vehicles = [.. rows.Where(r => r.Kind == NotificationKind.IncomingTransfer).Select(r => r.MovementId).OfType<Guid>()];
        var loads = vehicles.Count == 0 ? [] : await db.StockMovementLines.AsNoTracking().Where(l => vehicles.Contains(l.MovementId))
            .GroupBy(l => l.MovementId).Select(g => new { g.Key, Products = g.Select(l => l.ProductId).Distinct().Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Products, cancellationToken);

        var receipts = receiptIds.Count == 0 ? [] : await db.GoodsReceipts.AsNoTracking().Where(r => receiptIds.Contains(r.Id))
            .Select(r => new
            {
                r.Id, r.Code, r.SupplierId, r.CancelledAt,
                Products = db.GoodsReceiptLines.Where(l => l.ReceiptId == r.Id && db.GoodsReceiptDiscrepancies.Any(d => d.LineId == l.Id)).Select(l => l.ProductId).Distinct().Count(),
            })
            .ToDictionaryAsync(r => r.Id, cancellationToken);

        var counts = countIds.Count == 0 ? [] : await (
            from c in db.CountSessions.AsNoTracking()
            where countIds.Contains(c.Id)
            join bin in db.Bins on c.BinId equals bin.Id
            select new
            {
                c.Id, c.Code, c.Status, BinCode = bin.Code, bin.Kind,
                Products = db.CountLines.Where(l => l.SessionId == c.Id).Select(l => l.ProductId).Distinct().Count(),
            }).ToDictionaryAsync(c => c.Id, cancellationToken);

        List<Guid> partyIds = [.. orders.Values.Select(o => o.PartyId).Concat(receipts.Values.Select(r => r.SupplierId)).Distinct()];
        var partyNames = partyIds.Count == 0 ? new Dictionary<Guid, PartyReference>() : await parties.FindManyAsync(partyIds, cancellationToken);
        var branchNames = transfers.Count == 0 ? [] : (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Name);

        var documents = new Dictionary<long, Document>();
        foreach (var row in rows)
        {
            if (orders.GetValueOrDefault(row.DocumentId) is { } order)
            {
                var arrived = row.Kind == NotificationKind.ArrivedGoods;
                documents[row.Id] = new(order.Code, partyNames.GetValueOrDefault(order.PartyId)?.Name, arrived ? 0 : order.Products,
                    order.CancelledAt != null ? NotificationTexts.Cancelled
                        : !arrived && order.ClosedAt == null && order.Priority != OrderPriority.Urgent ? NotificationTexts.NotUrgent
                        : arrived && row.MovementId == null && order.ClosedAt == null ? NotificationTexts.NotWaiting
                        : NotificationTexts.Done);
            }
            else if (transfers.GetValueOrDefault(row.DocumentId) is { } transfer)
            {
                // Nothing of a request that has not left is wanted any more once its order is cancelled.
                var preparing = row.Kind == NotificationKind.UrgentOrder && transfer.Status == TransferStatus.Preparing;
                var done = transfer.Status == TransferStatus.Cancelled || (preparing && transfer.OrderCancelledAt != null) ? NotificationTexts.Cancelled
                    : preparing && transfer.OrderClosedAt == null && transfer.OrderPriority != OrderPriority.Urgent ? NotificationTexts.NotUrgent
                    : NotificationTexts.Done;
                documents[row.Id] = row.Kind == NotificationKind.IncomingTransfer
                    ? new(transfer.Code, branchNames.GetValueOrDefault(transfer.SourceBranchId), row.MovementId is { } vehicle ? loads.GetValueOrDefault(vehicle) : 0, done)
                    : new(transfer.Code, branchNames.GetValueOrDefault(transfer.TargetBranchId), transfer.Products, done);
            }
            else if (receipts.GetValueOrDefault(row.DocumentId) is { } receipt)
            {
                documents[row.Id] = new(receipt.Code, partyNames.GetValueOrDefault(receipt.SupplierId)?.Name, receipt.Products,
                    receipt.CancelledAt != null ? NotificationTexts.Cancelled : NotificationTexts.Done);
            }
            else if (counts.GetValueOrDefault(row.DocumentId) is { } count)
            {
                documents[row.Id] = new(count.Code, count.Kind == BinKind.Shelf ? count.BinCode : MovementTexts.AreaName(count.Kind), count.Products,
                    count.Status switch
                    {
                        CountStatus.Cancelled => NotificationTexts.Cancelled,
                        CountStatus.Counting => NotificationTexts.Recounting,
                        _ => NotificationTexts.Done,
                    });
            }
        }

        return documents;
    }
}
