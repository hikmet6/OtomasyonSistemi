using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Orders;

/// <summary>Makes the entries of an order's history (K5), for the engine and the order operations alike.</summary>
internal static class OrderHistory
{
    public static CustomerOrderEvent Entry(
        Guid companyId, Guid orderId, OrderEventKind kind, Guid? userId, DateTimeOffset at, Guid? productId = null, decimal? previous = null,
        decimal? quantity = null, Guid? movementId = null, string? note = null, string? key = null, byte[]? hash = null) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            CompanyId = companyId,
            OrderId = orderId,
            Kind = kind,
            ProductId = productId,
            PreviousQuantity = previous,
            Quantity = quantity,
            MovementId = movementId,
            Note = note,
            IdempotencyKey = key,
            RequestHash = hash,
            CreatedAt = at,
            CreatedBy = userId,
        };
}
