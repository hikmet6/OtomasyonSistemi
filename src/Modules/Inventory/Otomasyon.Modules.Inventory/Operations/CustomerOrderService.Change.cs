using Microsoft.AspNetCore.Http;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Inventory.Transfers;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>Changing the quantities of an order, cancelling it and correcting its header (T2-03, K14).</summary>
internal sealed partial class CustomerOrderService
{
    public const string NothingChangedMessage = "Değişen bir şey yok.";

    public const string CancelInsteadMessage = "Siparişte ürün kalmıyor; bunun yerine siparişi iptal edin.";

    public const string NotInOrderMessage = "Bu ürün bu siparişte yok.";

    public const string RaisedAndReturnedMessage = "Miktarı artırılan ürün aynı işlemde rafa geri alınamaz.";

    public const string RaiseForbiddenMessage = OrderTexts.RaiseForbidden;

    public const string LowerForbiddenMessage = OrderTexts.LowerForbidden;

    /// <summary>A quantity asked for, checked against its card.</summary>
    private sealed record WantedQuantity(int Index, ProductInfo Product, decimal Quantity);

    /// <summary>
    /// Sets the quantities the order wants (whole quantities, not differences). More is allocated as far as it is free; less
    /// frees what waits first, then what is allocated here, then what is not picked yet of the goods other locations send for it
    /// (T2-08, K7). Below what is delivered never; below what is delivered and lies in
    /// Ayrılanlar and Gidecekler only when <see cref="ChangeOrderQuantitiesRequest.Returns"/> takes the difference back to shelves,
    /// which is one Unreserve movement with the change as its document step.
    /// </summary>
    public async Task<OrderOutcome> ChangeQuantitiesAsync(Guid id, ChangeOrderQuantitiesRequest request, CancellationToken cancellationToken)
    {
        StockOperationResult? posted = null;
        IEnumerable<object?> body =
        [
            .. (request.Lines ?? []).SelectMany(l => l is null ? new object?[] { null } : [l.ProductId, l.Quantity]),
            "returns",
            .. (request.Returns ?? []).SelectMany(r => r is null ? new object?[] { null } : [r.ProductId, r.Quantity, r.ToBinId]),
        ];
        var outcome = await ChangeAsync(id, "quantities", request.IdempotencyKey, request.Version, body, ordersOnly: true, async (order, form) =>
        {
            var (wanted, problem) = await ResolveQuantitiesAsync(request.Lines, cancellationToken);
            if (problem is not null)
            {
                return problem;
            }

            var returns = request.Returns ?? [];
            var mayRaise = await operations.MayAsync(InventoryPermissions.ReservationsCreate);
            var mayLower = await operations.MayAsync(InventoryPermissions.ReservationsCancel);
            if (returns.Count > 0 && !mayLower)
            {
                return new OperationProblem(StatusCodes.Status403Forbidden, LowerForbiddenMessage);
            }

            OperationProblem? Change(OrderWork work) => SetQuantities(work, wanted!, returns, mayRaise, mayLower);
            if (returns.Count == 0)
            {
                return await WriteAndCutAsync(order, form, request.Version!, Change, cancellationToken);
            }

            var detail = await ReadDetailAsync(order, cancellationToken);
            if (CheckLeft(detail, [.. returns.Select(r => new OrderTakeLine(r?.ProductId ?? Guid.Empty, r?.Quantity ?? 0m, false))], "returns") is { } left)
            {
                return left;
            }

            (posted, var refused) = await PostReturnAsync(order, form, request.Version!, returns, detail, null, Change, cancellationToken);
            return refused;
        }, cancellationToken);
        return With(outcome, posted);
    }

    private static OperationProblem? SetQuantities(
        OrderWork work, List<WantedQuantity> wanted, IReadOnlyList<ReturnLine> returns, bool mayRaise, bool mayLower)
    {
        var changed = returns.Count > 0;
        foreach (var (index, product, quantity) in wanted)
        {
            if (work.Lines.GetValueOrDefault(product.Id) is not { Quantity: { } before } line)
            {
                return OperationProblem.Invalid($"lines[{index}].productId", NotInOrderMessage);
            }

            if (quantity == before)
            {
                continue;
            }

            if (quantity > before ? !mayRaise : !mayLower)
            {
                return new OperationProblem(StatusCodes.Status403Forbidden, quantity > before ? RaiseForbiddenMessage : LowerForbiddenMessage);
            }

            // With a movement in this transaction the goods taken back have left Ayrılanlar already.
            var delivered = work.Goods.GetValueOrDefault(product.Id).Delivered;
            var bound = work.Bound(product.Id);
            if (quantity < bound)
            {
                return new OperationProblem(
                    StatusCodes.Status400BadRequest,
                    quantity < delivered
                        ? OrderTexts.BelowDelivered(Amount(delivered))
                        : $"{Amount(bound - delivered)} {OrderTexts.HeldAt(bound - delivered, work.Goods.GetValueOrDefault(product.Id).InOutgoing)}; miktarı {Amount(quantity)} yapmak için {Amount(bound - quantity)} rafa geri alın.",
                    $"lines[{index}].quantity",
                    bound);
            }

            // More of it is wanted: what went back would be free for this order again at once.
            if (quantity > before && returns.Any(r => r.ProductId == product.Id))
            {
                return OperationProblem.Invalid("returns", RaisedAndReturnedMessage);
            }

            changed = true;
            work.Record(OrderEventKind.QuantityChanged, product.Id, before, quantity);
            work.Release(product.Id, Math.Max(0m, quantity - bound - work.Goods.GetValueOrDefault(product.Id).Coming));
            line.Quantity = quantity;
            line.EnteredQuantity = null;
            if (quantity > before)
            {
                work.Allocate(product.Id);
                if (!product.IsActive && work.Waiting(product.Id) is > 0 and var waiting)
                {
                    return new OperationProblem(
                        StatusCodes.Status400BadRequest, $"Pasif karta yeni mal gelmez: en çok {Amount(quantity - waiting)} istenebilir.",
                        $"lines[{index}].quantity", quantity - waiting);
                }
            }
        }

        if (!changed)
        {
            return OperationProblem.Invalid("lines", NothingChangedMessage);
        }

        if (work.Lines.Values.All(l => l.Quantity is null or 0m))
        {
            return OperationProblem.Invalid("lines", CancelInsteadMessage);
        }

        // Goods taken back without a smaller quantity still make an entry, so the form's key is kept.
        if (!work.HasEntries)
        {
            work.Record(OrderEventKind.HeaderChanged, note: "Rafa geri alındı");
        }

        return null;
    }

    private async Task<(List<WantedQuantity>? Lines, OperationProblem? Problem)> ResolveQuantitiesAsync(
        IReadOnlyList<OrderQuantity>? lines, CancellationToken cancellationToken)
    {
        if (lines is not { Count: > 0 })
        {
            return (null, OperationProblem.Invalid("lines", "En az bir satır girin."));
        }

        if (lines.Count > OrderLimits.MaxLines || lines.Any(l => l is null) || lines.DistinctBy(l => l.ProductId).Count() != lines.Count)
        {
            return (null, OperationProblem.Invalid("lines", "Her ürün bir kez gönderilir."));
        }

        var products = await catalog.FindManyAsync([.. lines.Select(l => l.ProductId)], cancellationToken);
        var wanted = new List<WantedQuantity>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            var (productId, quantity) = lines[i];
            if (!products.TryGetValue(productId, out var product))
            {
                return (null, OperationProblem.Invalid($"lines[{i}].productId", NotInOrderMessage));
            }

            // Zero takes the product off the order; anything else is a stock quantity in the base unit.
            var wrong = quantity == 0m ? null : StockQuantityRules.Check(quantity) ?? StockQuantityRules.ToBase(quantity, 1m, product.BaseUnitAllowsFraction).Problem;
            if (wrong is not null)
            {
                return (null, OperationProblem.Invalid($"lines[{i}].quantity", wrong));
            }

            wanted.Add(new WantedQuantity(i, product, quantity));
        }

        return (wanted, null);
    }

    /// <summary>
    /// Cancels an order (K14): its allocation is freed, at the senders of its transfers too, what lies in Ayrılanlar and Gidecekler goes back to shelves in the same
    /// operation (the shelf chosen, or the suggested one), its open pick list closes with it (T2-04, K19), and the quantities stay as they were. Nothing delivered comes back; the
    /// document is never deleted. Undoing the return movement opens the order again.
    /// </summary>
    public async Task<OrderOutcome> CancelAsync(Guid id, CancelOrderRequest request, CancellationToken cancellationToken)
    {
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        StockOperationResult? posted = null;
        IEnumerable<object?> body = [reason, .. (request.Shelves ?? []).SelectMany(s => s is null ? new object?[] { null } : [s.ProductId, s.ToBinId])];
        var outcome = await ChangeAsync(id, "cancel", request.IdempotencyKey, request.Version, body, ordersOnly: true, async (order, form) =>
        {
            if (reason?.Length > OrderLimits.ReasonLength)
            {
                return OperationProblem.Invalid("reason", $"Gerekçe en çok {OrderLimits.ReasonLength} karakter olabilir.");
            }

            OperationProblem? Cancel(OrderWork work)
            {
                work.Record(OrderEventKind.Cancelled, note: reason);
                foreach (var productId in work.Lines.Values.OrderBy(l => l.LineNo).Select(l => l.ProductId))
                {
                    work.Release(productId, 0m);
                }

                (work.Order.CancelledAt, work.Order.CancelledBy, work.Order.CancelReason) = (form.At, form.UserId, reason);

                // Goods that came into Ayrılanlar since the form was read would keep the cancelled order open.
                return work.Goods.Values.Any(g => g.Held > 0) ? Changed() : null;
            }

            var detail = await ReadDetailAsync(order, cancellationToken);
            var shelves = (request.Shelves ?? []).OfType<OrderReturnShelf>().GroupBy(s => s.ProductId).ToDictionary(g => g.Key, g => (Guid?)g.First().ToBinId);
            List<ReturnLine> returns = [.. detail.Lines.Where(l => l.Remaining > 0).Select(l => new ReturnLine(l.ProductId, l.Remaining, shelves.GetValueOrDefault(l.ProductId)))];
            if (returns.Count == 0)
            {
                return await WriteAndCutAsync(order, form, request.Version!, Cancel, cancellationToken);
            }

            (posted, var refused) = await PostReturnAsync(order, form, request.Version!, returns, detail, reason, Cancel, cancellationToken);
            return refused;
        }, cancellationToken);
        return With(outcome, posted);
    }

    /// <summary>
    /// Corrects the header: the priority, an order's delivery date (a date already there may stay even when it is gone) and
    /// the note. The customer and the location never change.
    /// </summary>
    public Task<OrderOutcome> UpdateAsync(Guid id, UpdateOrderRequest request, CancellationToken cancellationToken)
    {
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        return ChangeAsync(id, "header", request.IdempotencyKey, request.Version, [request.Priority, request.DeliveryDate, note], ordersOnly: false, async (order, form) =>
        {
            if (!Enum.IsDefined(request.Priority))
            {
                return OperationProblem.Invalid("priority", PriorityMessage);
            }

            if (note?.Length > OrderLimits.NoteLength)
            {
                return OperationProblem.Invalid("note", $"Not en çok {OrderLimits.NoteLength} karakter olabilir.");
            }

            if (order.Type == CustomerOrderType.Reservation && request.DeliveryDate is not null)
            {
                return OperationProblem.Invalid("deliveryDate", DeliveryOnReservationMessage);
            }

            if (request.DeliveryDate != order.DeliveryDate && OrderRules.CheckDeliveryDate(request.DeliveryDate, IstanbulDate.Today(clock)) is { } wrong)
            {
                return OperationProblem.Invalid("deliveryDate", wrong);
            }

            return await WriteAsync(order, form, request.Version!, [], work =>
            {
                var header = work.Order;
                var changes = new List<string>(3);
                if (header.Priority != request.Priority)
                {
                    changes.Add($"Öncelik: {OrderTexts.PriorityName(header.Priority)} → {OrderTexts.PriorityName(request.Priority)}");
                }

                if (header.DeliveryDate != request.DeliveryDate)
                {
                    changes.Add($"Teslim tarihi: {Day(header.DeliveryDate)} → {Day(request.DeliveryDate)}");
                }

                if (header.Note != note)
                {
                    changes.Add("Not değişti");
                }

                if (changes.Count == 0)
                {
                    return OperationProblem.Invalid("order", NothingChangedMessage);
                }

                (header.Priority, header.DeliveryDate, header.Note) = (request.Priority, request.DeliveryDate, note);
                work.Record(OrderEventKind.HeaderChanged, note: string.Join(" · ", changes));
                return null;
            }, cancellationToken);
        }, cancellationToken);
    }

    public const string PriorityMessage = "Öncelik Normal ya da Acil olmalı.";

    /// <summary>A date as the history writes it.</summary>
    private static string Day(DateOnly? day) => day?.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture) ?? "yok";

    /// <summary>
    /// Writes a change without a movement that may leave the order wanting less, and frees with it what its transfers no longer
    /// have to pick (T2-08, K7).
    /// </summary>
    private async Task<OperationProblem?> WriteAndCutAsync(
        CustomerOrder order, OrderForm form, byte[] version, Func<OrderWork, OperationProblem?> change, CancellationToken cancellationToken)
    {
        var (transfers, rows) = await PreparingAsync(order.Id, cancellationToken);
        return await WriteAsync(
            order, form, version, [], rows,
            before: async ct =>
            {
                await LockTransfersAsync(db, transfers, ct);
                return null;
            },
            async (work, ct) =>
            {
                if (change(work) is { } refused)
                {
                    return refused;
                }

                await TransferService.CutAsync(db, work, transfers, form.UserId, form.At, ct);
                return null;
            },
            after: null, cancellationToken);
    }

    /// <summary>
    /// Takes goods of the order back to shelves with <paramref name="change"/> as the document step of the movement (K9: the
    /// engine locks first, the header comes after the balances). The movement carries the form's key too.
    /// </summary>
    private async Task<(StockOperationResult? Posted, OperationProblem? Problem)> PostReturnAsync(
        CustomerOrder order, OrderForm form, byte[] version, IReadOnlyList<ReturnLine> returns, OrderDetail detail, string? note,
        Func<OrderWork, OperationProblem?> change, CancellationToken cancellationToken)
    {
        var (lines, noShelf) = ReturnLines(returns, detail, []);
        if (noShelf is not null)
        {
            return (null, noShelf);
        }

        var prepared = await operations.PrepareAsync(
            OperationRules.For(StockOperation.Unreserve), new StockOperationRequest(form.Key, lines!, order.BranchId, Note: note), order.Document, cancellationToken);
        if (prepared.Problem is { } invalid)
        {
            return (null, invalid);
        }

        var (transfers, rows) = await PreparingAsync(order.Id, cancellationToken);
        var step = PostingDocumentHeader.ForMovement(
            async (context, movementId, ct) =>
            {
                await LockTransfersAsync(context, transfers, ct);
                if (await AllocationStore.LockOrderAsync(context, order.Id, ct) is not { } current || !current.RowVersion.AsSpan().SequenceEqual(version))
                {
                    return ToFailure(Changed());
                }

                var work = await OrderWork.LoadAsync(context, current, form with { MovementId = movementId }, [], isNew: false, ct);
                if (change(work) is { } refused)
                {
                    return ToFailure(refused);
                }

                await TransferService.CutAsync(context, work, transfers, form.UserId, form.At, ct);
                await work.SaveAsync(settle: false, ct);
                return null;
            },
            OrderModel.EventKeyIndex) with { Elsewhere = rows };
        var outcome = await operations.PostAsync(
            prepared.Value! with { Request = prepared.Value!.Request with { Fingerprint = "order:" + Convert.ToHexString(form.Hash), NewDocument = step } }, cancellationToken);
        return (outcome.Result, outcome.Problem);
    }

    private static PostingFailure ToFailure(OperationProblem problem) => new(
        problem.Status switch
        {
            StatusCodes.Status400BadRequest => PostingFailureCode.Invalid,
            StatusCodes.Status403Forbidden => PostingFailureCode.Forbidden,
            _ => PostingFailureCode.Conflict,
        },
        problem.Message, Field: problem.Field, Available: problem.Available);

    private static OrderOutcome With(OrderOutcome outcome, StockOperationResult? posted) =>
        posted is not null && outcome.Result is { } result ? outcome with { Result = result with { Operation = posted } } : outcome;
}
