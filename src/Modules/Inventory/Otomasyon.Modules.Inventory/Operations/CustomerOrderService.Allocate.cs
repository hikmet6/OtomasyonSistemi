using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Orders;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>"Tahsis et" and "Siparişe dönüştür" (T2-03, K11, K13).</summary>
internal sealed partial class CustomerOrderService
{
    public const string NothingFreeMessage = "Tahsis edilecek serbest mal yok.";

    public const string AlreadyOrderMessage = "Bu belge zaten sipariş.";

    /// <summary>
    /// Allocates what is free to the products that wait, all of them or the ones named. Goods that come in are never
    /// allocated by themselves (K11): the order screen says they came, and someone presses this.
    /// </summary>
    public Task<OrderOutcome> AllocateAsync(Guid id, AllocateOrderRequest request, CancellationToken cancellationToken) =>
        ChangeAsync(id, "allocate", request.IdempotencyKey, request.Version, (request.ProductIds ?? []).Cast<object?>(), ordersOnly: true,
            (order, form) => WriteAsync(order, form, request.Version!, [], work =>
            {
                var given = work.Lines.Values.OrderBy(l => l.LineNo)
                    .Where(l => request.ProductIds is null || request.ProductIds.Contains(l.ProductId))
                    .Select(l => l.ProductId).ToList()
                    .Sum(work.Allocate);
                return given > 0 ? null : OperationProblem.Invalid("order", NothingFreeMessage);
            }, cancellationToken), cancellationToken);

    /// <summary>
    /// Turns an open reservation into an order, one way (K13): the code, the id and the kind the ledger names it by stay,
    /// the goods stay in Ayrılanlar and no movement is written, so Satılabilir does not change. Each product wants what
    /// is delivered and what lies there; the last day goes (kept in the history) and a delivery date may come.
    /// </summary>
    public Task<OrderOutcome> ConvertAsync(Guid id, ConvertOrderRequest request, CancellationToken cancellationToken) =>
        ChangeAsync(id, "convert", request.IdempotencyKey, request.Version, [request.DeliveryDate], ordersOnly: false,
            async (order, form) =>
            {
                if (order.Type != CustomerOrderType.Reservation)
                {
                    return OperationProblem.Invalid("reservation", AlreadyOrderMessage);
                }

                if (OrderRules.CheckDeliveryDate(request.DeliveryDate, IstanbulDate.Today(clock)) is { } wrong)
                {
                    return OperationProblem.Invalid("deliveryDate", wrong);
                }

                return await WriteAsync(order, form, request.Version!, [], elsewhere: null, before: null, (work, _) => Task.FromResult(Convert(work)),
                    // An urgent reservation is an urgent order from now on (T2-13); under the version read its priority is this one.
                    after: ct => order.Priority == OrderPriority.Urgent ? TellUrgentAsync(order, ct) : Task.CompletedTask, cancellationToken);

                OperationProblem? Convert(OrderWork work)
                {
                    // Read again under the lock: the last goods may have been delivered since.
                    if (work.Goods.Values.All(g => g.Held <= 0))
                    {
                        return OperationProblem.Invalid("reservation", ReservationRules.ClosedMessage);
                    }

                    work.Record(OrderEventKind.Converted, note: work.Order.ExpiresAt is { } last
                        ? "Son gün: " + Day(last)
                        : null);
                    foreach (var productId in work.Goods.Keys.Where(p => work.Bound(p) > 0).Order())
                    {
                        work.LineOf(productId).Quantity = work.Bound(productId);
                    }

                    work.Order.Type = CustomerOrderType.Order;
                    work.Order.ExpiresAt = null;
                    work.Order.DeliveryDate = request.DeliveryDate;
                    work.Order.ConvertedAt = form.At;
                    work.Order.ConvertedBy = form.UserId;
                    return null;
                }
            }, cancellationToken);
}
