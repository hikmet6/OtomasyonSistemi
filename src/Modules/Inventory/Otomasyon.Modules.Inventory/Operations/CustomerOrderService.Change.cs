using Microsoft.AspNetCore.Http;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Distribution;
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

    public const string RaiseForbiddenMessage = OrderTexts.RaiseForbidden;

    public const string LowerForbiddenMessage = OrderTexts.LowerForbidden;

    /// <summary>A quantity asked for, checked against its card.</summary>
    private sealed record WantedQuantity(int Index, ProductInfo Product, decimal Quantity);

    /// <summary>
    /// Sets the quantities the order wants (whole quantities, not differences). More is allocated as far as it is free; less
    /// frees what waits first, then what is allocated here, then what is not picked yet of the goods other locations send for it
    /// (T2-08, K7). Below what is delivered never. Nothing moves (T2-09, K2): goods in Ayrılanlar and Gidecekler above the new
    /// quantity lie there to be put back on a shelf, and are the order's again when it wants more once more. An order that wants no
    /// more than it was given settles its place on a distribution list (T2-09, K7), which closes with the last one.
    /// </summary>
    public async Task<OrderOutcome> ChangeQuantitiesAsync(Guid id, ChangeOrderQuantitiesRequest request, CancellationToken cancellationToken)
    {
        IEnumerable<object?> body = (request.Lines ?? []).SelectMany(l => l is null ? new object?[] { null } : [l.ProductId, l.Quantity]);
        return await ChangeAsync(id, "quantities", request.IdempotencyKey, request.Version, body, ordersOnly: true, async (order, form) =>
        {
            var (wanted, problem) = await ResolveQuantitiesAsync(request.Lines, cancellationToken);
            if (problem is not null)
            {
                return problem;
            }

            var mayRaise = await operations.MayAsync(InventoryPermissions.ReservationsCreate);
            var mayLower = await operations.MayAsync(InventoryPermissions.ReservationsCancel);
            return await WriteAndCutAsync(
                order, form, request.Version!, work => SetQuantities(work, wanted!, mayRaise, mayLower), cancellationToken,
                after: ct => DistributionListCloser.CloseSettledAsync(db, id, form.UserId, clock, ct));
        }, cancellationToken);
    }

    private static OperationProblem? SetQuantities(OrderWork work, List<WantedQuantity> wanted, bool mayRaise, bool mayLower)
    {
        var changed = false;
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

            var there = work.Goods.GetValueOrDefault(product.Id);
            if (quantity < there.Delivered)
            {
                return new OperationProblem(
                    StatusCodes.Status400BadRequest, OrderTexts.BelowDelivered(Amount(there.Delivered)), $"lines[{index}].quantity", there.Delivered);
            }

            changed = true;
            work.Record(OrderEventKind.QuantityChanged, product.Id, before, quantity);
            work.Release(product.Id, Math.Max(0m, quantity - work.Bound(product.Id) - there.Coming));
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
    /// Cancels an order (K14): its allocation is freed, at the senders of its transfers too, its open pick list closes with it
    /// (T2-04, K19), and the quantities stay as they were. Nothing moves (T2-09, K2): what lies in Ayrılanlar and Gidecekler is to
    /// be put back on a shelf, and the last of it closes the order. Nothing delivered comes back; the document is never deleted,
    /// and nothing brings a cancelled order back.
    /// </summary>
    public async Task<OrderOutcome> CancelAsync(Guid id, CancelOrderRequest request, CancellationToken cancellationToken)
    {
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        return await ChangeAsync(id, "cancel", request.IdempotencyKey, request.Version, [reason], ordersOnly: true, async (order, form) =>
        {
            if (reason?.Length > OrderLimits.ReasonLength)
            {
                return OperationProblem.Invalid("reason", $"Gerekçe en çok {OrderLimits.ReasonLength} karakter olabilir.");
            }

            return await WriteAndCutAsync(order, form, request.Version!, work =>
            {
                work.Record(OrderEventKind.Cancelled, note: reason);
                foreach (var productId in work.Lines.Values.OrderBy(l => l.LineNo).Select(l => l.ProductId))
                {
                    work.Release(productId, 0m);
                }

                (work.Order.CancelledAt, work.Order.CancelledBy, work.Order.CancelReason) = (form.At, form.UserId, reason);
                return null;
            }, cancellationToken, after: ct => DistributionListCloser.CloseSettledAsync(db, id, form.UserId, clock, ct));
        }, cancellationToken);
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

            var raised = false;
            return await WriteAsync(order, form, request.Version!, [], elsewhere: null, before: null, (work, _) => Task.FromResult(Correct(work)),
                after: ct => raised ? TellRaisedAsync(order, ct) : Task.CompletedTask, cancellationToken);

            OperationProblem? Correct(OrderWork work)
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

                raised = header.Type == CustomerOrderType.Order && header.Priority != OrderPriority.Urgent && request.Priority == OrderPriority.Urgent;
                (header.Priority, header.DeliveryDate, header.Note) = (request.Priority, request.DeliveryDate, note);
                work.Record(OrderEventKind.HeaderChanged, note: string.Join(" · ", changes));
                return null;
            }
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
        CustomerOrder order, OrderForm form, byte[] version, Func<OrderWork, OperationProblem?> change, CancellationToken cancellationToken,
        Func<CancellationToken, Task>? after = null)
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
            after, cancellationToken);
    }

    private static PostingFailure ToFailure(OperationProblem problem) => new(
        problem.Status switch
        {
            StatusCodes.Status400BadRequest => PostingFailureCode.Invalid,
            StatusCodes.Status403Forbidden => PostingFailureCode.Forbidden,
            _ => PostingFailureCode.Conflict,
        },
        problem.Message, Field: problem.Field, Available: problem.Available);
}
