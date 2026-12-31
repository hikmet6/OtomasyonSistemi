using Microsoft.AspNetCore.Http;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>Changing the prices of an open document by themselves (T2-04, K20).</summary>
internal sealed partial class CustomerOrderService
{
    public const string PriceFillForbiddenMessage = "Siparişe fiyat yazma yetkiniz yok.";

    /// <summary>
    /// Fills, changes or removes the prices of products on an open order or reservation; a reservation's product without a
    /// line gets one that keeps the price only. Filling an empty price needs the right to write orders, changing or removing
    /// one the right to change prices (K26). Nothing already delivered changes: a delivery takes the price the document has
    /// when it is written (K16).
    /// </summary>
    public Task<OrderOutcome> ChangePricesAsync(Guid id, ChangeOrderPricesRequest request, CancellationToken cancellationToken)
    {
        IEnumerable<object?> body = (request.Lines ?? []).SelectMany(l => l is null ? new object?[] { null } : [l.ProductId, l.UnitPrice, l.Currency, l.Rate]);
        return ChangeAsync(id, "prices", request.IdempotencyKey, request.Version, body, ordersOnly: false, async (order, form) =>
        {
            if (request.Lines is not { Count: > 0 } lines || lines.Any(l => l is null))
            {
                return OperationProblem.Invalid("lines", "En az bir satır girin.");
            }

            if (lines.Count > OrderLimits.MaxLines || lines.DistinctBy(l => l.ProductId).Count() != lines.Count)
            {
                return OperationProblem.Invalid("lines", "Her ürün bir kez gönderilir.");
            }

            var prices = new List<LinePrice?>(lines.Count);
            for (var i = 0; i < lines.Count; i++)
            {
                if (lines[i].UnitPrice is not { } unitPrice)
                {
                    prices.Add(null);
                    continue;
                }

                if (CurrencyRules.Check(unitPrice, lines[i].Currency, lines[i].Rate) is { } wrong)
                {
                    return OperationProblem.Invalid($"lines[{i}].{wrong.Field}", wrong.Message);
                }

                prices.Add(new LinePrice(unitPrice, CurrencyRules.Normalize(lines[i].Currency), lines[i].Rate));
            }

            var mayFill = await operations.MayAsync(InventoryPermissions.ReservationsCreate);
            var mayChange = await operations.MayAsync(InventoryPermissions.PriceChange);
            return await WriteAsync(order, form, request.Version!, lines.Select(l => l.ProductId), work => SetPrices(work, lines, prices, mayFill, mayChange), cancellationToken);
        }, cancellationToken);
    }

    private static OperationProblem? SetPrices(OrderWork work, IReadOnlyList<OrderPrice> lines, List<LinePrice?> prices, bool mayFill, bool mayChange)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var productId = lines[i].ProductId;
            var isOrder = work.Order.Type == CustomerOrderType.Order;
            if (isOrder ? work.Lines.GetValueOrDefault(productId) is not { Quantity: > 0 } : work.Goods.GetValueOrDefault(productId).Reserved <= 0)
            {
                return OperationProblem.Invalid($"lines[{i}].productId", isOrder ? OrderRules.NotInOrderMessage : NotInReservationMessage);
            }

            var before = work.Lines.GetValueOrDefault(productId) is { } known ? PriceOf(known) : null;
            if (before == prices[i])
            {
                continue;
            }

            if (before is null ? !mayFill : !mayChange)
            {
                return new OperationProblem(
                    StatusCodes.Status403Forbidden, before is null ? PriceFillForbiddenMessage : PriceChangeForbiddenMessage, $"lines[{i}].unitPrice");
            }

            var line = work.LineOf(productId);
            (line.UnitPrice, line.Currency, line.Rate) = (prices[i]?.UnitPrice, prices[i]?.Currency, prices[i]?.Rate);
            work.Record(OrderEventKind.HeaderChanged, productId, note: PriceNote(before, prices[i]));
        }

        return work.HasEntries ? null : OperationProblem.Invalid("lines", NothingChangedMessage);
    }

    private static LinePrice? PriceOf(CustomerOrderLine line) =>
        line.UnitPrice is { } price ? new LinePrice(price, CurrencyRules.Normalize(line.Currency), line.Rate) : null;

    /// <summary>An entry about a price is a header change that names a product; its note is only for who may see prices.</summary>
    private static bool IsPriceNote(CustomerOrderEvent entry) => entry is { Kind: OrderEventKind.HeaderChanged, ProductId: not null };

    private static string PriceNote(LinePrice? before, LinePrice? after) => $"Fiyat: {PriceText(before)} → {PriceText(after)}";

    private static string PriceText(LinePrice? price) => price is null
        ? "yok"
        : $"{price.UnitPrice.ToString("0.####", Turkish)} {price.Currency}" + (price.Rate is { } rate ? $" (kur {rate.ToString("0.######", Turkish)})" : string.Empty);
}
