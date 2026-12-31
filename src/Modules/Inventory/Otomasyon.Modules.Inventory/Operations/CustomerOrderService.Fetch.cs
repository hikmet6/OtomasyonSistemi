using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Picking;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Inventory.Transfers;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>
/// "Depodan getir" and "İsteği geri çek" (T2-08): goods an order waits for are asked from another location by a transfer bound
/// to the order, which has all of them allocated there from the start.
/// </summary>
internal sealed partial class CustomerOrderService
{
    public const string FetchFromHereMessage = "Mal siparişin lokasyonundan başka bir lokasyondan istenir.";

    public const string NoViewAtSourceMessage = "Gönderen lokasyona erişiminiz yok.";

    public const string FetchForOrdersMessage = "Başka lokasyondan yalnız sipariş için mal istenir.";

    public const string AlreadyPickedMessage = "Depo topladı; rafa geri almayı depo yapar.";

    /// <summary>The reason a transfer given up from the order's side is cancelled with.</summary>
    public const string WithdrawnReason = "Sipariş isteği geri çekti";

    /// <summary>What one product is asked for from another location; <paramref name="Index"/> is the form's line.</summary>
    private readonly record struct AskedLine(int Index, Guid ProductId, decimal Quantity);

    /// <summary>
    /// Asks another location for goods the order waits for, at most what waits (K9): in one transaction the transfer is opened
    /// and all of it allocated at the sender, or nothing is written (K2). The caller works at the order's location and sees
    /// the sender; the requests of other transfers are not taken off what is free there, they hold nothing.
    /// </summary>
    public async Task<OrderOutcome> FetchAsync(Guid id, FetchOrderRequest request, CancellationToken cancellationToken)
    {
        string? code = null;
        var transferId = TransferRules.FetchIdFor(await company.GetCompanyIdAsync(cancellationToken), request.IdempotencyKey ?? string.Empty);
        IEnumerable<object?> body = [request.SourceBranchId, .. (request.Lines ?? []).SelectMany(l => l is null ? new object?[] { null } : [l.ProductId, l.Quantity])];
        var outcome = await ChangeAsync(id, "fetch", request.IdempotencyKey, request.Version, body, ordersOnly: true, async (order, form) =>
        {
            if (await CheckSourceAsync(request.SourceBranchId, order.BranchId, cancellationToken) is { } wrongSource)
            {
                return wrongSource;
            }

            var (wanted, problem) = await ResolveQuantitiesAsync(request.Lines, cancellationToken);
            if (problem is not null)
            {
                return problem;
            }

            if (wanted!.Find(w => w.Quantity == 0) is { } nothing)
            {
                return OperationProblem.Invalid($"lines[{nothing.Index}].quantity", StockQuantityRules.Check(0m)!);
            }

            List<AskedLine> asked = [.. wanted.Select(w => new AskedLine(w.Index, w.Product.Id, w.Quantity))];
            return await WriteAsync(
                order, form, request.Version!, [], [.. asked.Select(a => (request.SourceBranchId, a.ProductId))], before: null,
                async (work, ct) =>
                {
                    foreach (var (index, product, quantity) in wanted)
                    {
                        if (work.Lines.GetValueOrDefault(product.Id) is not { Quantity: > 0 })
                        {
                            return OperationProblem.Invalid($"lines[{index}].productId", OrderRules.NotInOrderMessage);
                        }

                        if (work.Waiting(product.Id) is var waiting && quantity > waiting)
                        {
                            return TooMuch(index, $"Sipariş bu üründen {MovementTexts.Number(waiting)} bekliyor; fazlası istenmez.", waiting);
                        }
                    }

                    if (await ShortAtAsync(request.SourceBranchId, asked, ct) is { } tooMuch)
                    {
                        return tooMuch;
                    }

                    // Drawn when nothing can refuse the transfer any more, and once however often the attempt starts over.
                    Ask(work, transferId, code ??= await db.NextTransferCodeAsync(ct), request.SourceBranchId, asked);
                    return null;
                },
                after: async ct =>
                {
                    await AllocateAtAsync(request.SourceBranchId, asked, ct);
                    if (order.Priority == OrderPriority.Urgent)
                    {
                        await TellUrgentRequestAsync(transferId, request.SourceBranchId, ct);
                    }
                },
                cancellationToken);
        }, cancellationToken);
        return Of(outcome, transferId);
    }

    private static OperationProblem TooMuch(int index, string message, decimal available) =>
        new(StatusCodes.Status400BadRequest, message, $"lines[{index}].quantity", available);

    /// <summary>The first line that asks for more than the sender has free, by what stands under the lock of its rows; null when there is none.</summary>
    private async Task<OperationProblem?> ShortAtAsync(Guid sourceBranchId, IReadOnlyList<AskedLine> asked, CancellationToken cancellationToken)
    {
        List<Guid> products = [.. asked.Select(a => a.ProductId)];
        var stock = await AllocationStore.StockAsync(db, sourceBranchId, products, cancellationToken);
        var allocated = await AllocationStore.ReadAsync(db, sourceBranchId, products, cancellationToken);
        foreach (var (index, productId, quantity) in asked)
        {
            if (OrderRules.Free(stock[productId], allocated[productId]) is var free && quantity > free)
            {
                return TooMuch(index, $"Gönderen lokasyonda satılabilir {MovementTexts.Number(Math.Max(0m, free))} var.", Math.Max(0m, free));
            }
        }

        return null;
    }

    /// <summary>Adds the transfer that fetches the lines for the order, and tells its history.</summary>
    private void Ask(OrderWork work, Guid transferId, string code, Guid sourceBranchId, IReadOnlyList<AskedLine> asked)
    {
        BoundTransfers.AddBound(db, transferId, work.Order, code, sourceBranchId, [.. asked.Select(a => (a.ProductId, a.Quantity))]);
        foreach (var line in asked)
        {
            work.Record(OrderEventKind.Requested, line.ProductId, quantity: line.Quantity, note: code);
        }
    }

    /// <summary>The totals at the sender take what the new transfer has allocated, in the order the rows are locked in.</summary>
    private async Task AllocateAtAsync(Guid sourceBranchId, IReadOnlyList<AskedLine> asked, CancellationToken cancellationToken)
    {
        foreach (var line in asked.OrderBy(a => a.ProductId))
        {
            await AllocationStore.AddAsync(db, sourceBranchId, line.ProductId, line.Quantity, cancellationToken);
        }
    }

    /// <summary>
    /// The counter's way opens the depot's pick list too (K10), once the order stands. The list holds no goods, so an order is as
    /// good without it: whatever goes wrong is logged, the depot opens the list by hand, and the same form sent again opens it.
    /// </summary>
    private async Task OpenListAsync(Guid transferId, string key)
    {
        try
        {
            // The order is written: a caller who hangs up now still gets the list opened.
            if (await pickLists.OpenForFetchAsync(transferId, key, CancellationToken.None) is { } problem)
            {
                ListRefused(logger, transferId, problem.Message);
            }
        }
        catch (Exception exception)
        {
            db.ChangeTracker.Clear();
            ListFailed(logger, exception, transferId);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No pick list was opened for transfer {TransferId}: {Reason} The order stands; the sender opens the list by hand.")]
    private static partial void ListRefused(ILogger logger, Guid transferId, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "The pick list of transfer {TransferId} could not be opened. The order stands; the sender opens the list by hand.")]
    private static partial void ListFailed(ILogger logger, Exception exception, Guid transferId);

    /// <summary>
    /// Gives a request up while nothing of it is picked (K7): the transfer is cancelled, its open pick list closes with it, and
    /// what it had allocated is free at the sender and waits on the order again. No stock moves. A delivered order gives up what
    /// is still prepared for it too, and stays delivered.
    /// </summary>
    public async Task<OrderOutcome> WithdrawFetchAsync(Guid id, Guid transferId, WithdrawFetchRequest request, CancellationToken cancellationToken)
    {
        var outcome = await ChangeAsync(id, "withdraw", request.IdempotencyKey, request.Version, [transferId], ordersOnly: true, async (order, form) =>
        {
            // A transfer's order, sender and products never change, so they are read before the locks.
            var transfer = await db.Transfers.AsNoTracking().SingleOrDefaultAsync(t => t.Id == transferId && t.OrderId == order.Id, cancellationToken);
            if (transfer is null)
            {
                return new OperationProblem(StatusCodes.Status404NotFound, TransferService.NotFoundMessage);
            }

            var products = await db.TransferLines.Where(l => l.TransferId == transferId).Select(l => l.ProductId).ToListAsync(cancellationToken);
            var source = new DocumentRef(DocumentKind.Transfer, transferId);
            List<(Guid ProductId, decimal Quantity)> freed = [];
            return await WriteAsync(
                order, form, request.Version!, [], [.. products.Select(p => (transfer.SourceBranchId, p))],
                before: ct => BoundTransfers.CancelPreparingAsync(db, transferId, form.UserId, WithdrawnReason, form.At, AlreadyPickedMessage, ct),
                async (work, ct) =>
                {
                    freed = await BoundTransfers.ReleaseAsync(db, transferId, ct);
                    var note = TransferRules.ReleasedNote(transfer.Code, TransferRules.WithdrawnWord);
                    foreach (var (productId, quantity) in freed)
                    {
                        work.Record(OrderEventKind.RequestReleased, productId, quantity: quantity, note: note);
                    }

                    // A count may have taken all it had: the form's key is kept with an entry all the same.
                    if (freed.Count == 0)
                    {
                        work.Record(OrderEventKind.RequestReleased, products[0], quantity: 0m, note: note);
                    }

                    return null;
                },
                after: async ct =>
                {
                    await PickSources.CloseListsAsync(db, source, form.At, ct);
                    foreach (var (productId, quantity) in freed.OrderBy(f => f.ProductId))
                    {
                        await AllocationStore.AddAsync(db, transfer.SourceBranchId, productId, -quantity, ct);
                    }
                },
                cancellationToken);
        }, cancellationToken, deliveredToo: true);
        return Of(outcome, transferId);
    }

    /// <summary>
    /// The transfers of an order that have not left, in id order, and the rows their products have at the senders: what a
    /// cancelled or lowered order locks and may free (K7). Read before the locks: a transfer opened since changed the order,
    /// whose version the operation is held to, and one that left since is found so under its lock.
    /// </summary>
    private async Task<(List<Guid> Transfers, List<(Guid BranchId, Guid ProductId)> Rows)> PreparingAsync(Guid orderId, CancellationToken cancellationToken)
    {
        IQueryable<Transfer> transfers = db.Transfers.AsNoTracking().Where(t => t.OrderId == orderId && t.Status == TransferStatus.Preparing);
        var found = await (from t in transfers join l in db.TransferLines on t.Id equals l.TransferId select new { t.Id, t.SourceBranchId, l.ProductId })
            .ToListAsync(cancellationToken);
        return ([.. found.Select(f => f.Id).Distinct().Order()], [.. found.Select(f => (f.SourceBranchId, f.ProductId))]);
    }

    private static async Task LockTransfersAsync(InventoryDbContext context, IEnumerable<Guid> transferIds, CancellationToken cancellationToken)
    {
        foreach (var id in transferIds)
        {
            await TransferRules.LockAsync(context, id, cancellationToken);
        }
    }

    private static OrderOutcome Of(OrderOutcome outcome, Guid transferId) =>
        outcome.Result is { } result ? outcome with { Result = result with { TransferId = transferId } } : outcome;

    private async Task<OperationProblem?> CheckSourceAsync(Guid sourceBranchId, Guid branchId, CancellationToken cancellationToken) =>
        sourceBranchId == Guid.Empty ? OperationProblem.Invalid("sourceBranchId", "Gönderen lokasyonu seçin.")
        : sourceBranchId == branchId ? OperationProblem.Invalid("sourceBranchId", FetchFromHereMessage)
        : await branches.FindAsync(sourceBranchId, cancellationToken) is null ? OperationProblem.Invalid("sourceBranchId", "Lokasyon bulunamadı.")
        : !await access.CanViewAsync(sourceBranchId, cancellationToken) ? new OperationProblem(StatusCodes.Status403Forbidden, NoViewAtSourceMessage)
        : null;

    /// <summary>The transfers bound to the order, the newest first, with what each is still to bring.</summary>
    private async Task<List<OrderFetch>> FetchesAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var transfers = await db.Transfers.AsNoTracking().Where(t => t.OrderId == orderId)
            .OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Code).ToListAsync(cancellationToken);
        if (transfers.Count == 0)
        {
            return [];
        }

        var ids = transfers.Select(t => t.Id).ToList();
        var lines = (await db.TransferLines.AsNoTracking().Where(l => ids.Contains(l.TransferId)).OrderBy(l => l.LineNo).ToListAsync(cancellationToken))
            .ToLookup(l => l.TransferId);
        var coming = (await OrderGoods.ComingAsync(db, [orderId], cancellationToken)).ToLookup(c => (c.TransferId, c.ProductId), c => c.Quantity);
        var picked = await db.StockQuants.AsNoTracking()
            .Where(q => q.DocumentKind == DocumentKind.Transfer && ids.Contains(q.DocumentId) && q.Quantity > 0 && q.BinKind == BinKind.Outgoing)
            .Select(q => q.DocumentId).ToHashSetAsync(cancellationToken);
        var arrived = await (
            from l in db.StockMovementLines.AsNoTracking()
            join m in db.StockMovements on l.MovementId equals m.Id
            where m.DocumentKind == DocumentKind.Transfer && ids.Contains(m.DocumentId) && m.Kind == MovementKind.TransferReceipt
            group l.Quantity by new { m.DocumentId, l.ProductId } into g
            select new { g.Key.DocumentId, g.Key.ProductId, Quantity = g.Sum() })
            .ToDictionaryAsync(g => (g.DocumentId, g.ProductId), g => g.Quantity, cancellationToken);
        var codes = (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);
        return [.. transfers.Select(t => new OrderFetch(
            t.Id, t.Code, t.SourceBranchId, codes.GetValueOrDefault(t.SourceBranchId) ?? string.Empty, t.Status, t.CreatedAt,
            [.. lines[t.Id].Select(l => new OrderFetchLine(l.ProductId, l.Quantity, coming[(t.Id, l.ProductId)].Sum())
            {
                Arrived = arrived.GetValueOrDefault((t.Id, l.ProductId)),
            })])
        {
            AnyPicked = picked.Contains(t.Id),
            AllPicked = picked.Contains(t.Id) && lines[t.Id].All(l => l.AllocatedQuantity == 0),
        })];
    }
}
