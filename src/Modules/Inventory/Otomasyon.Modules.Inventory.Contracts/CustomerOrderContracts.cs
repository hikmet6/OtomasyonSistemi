namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>
/// The orders (Sipariş) another module makes and follows (ADR 0001, 0030). It is a transaction of its own: a caller that keeps a record
/// beside the order repeats the call with the same key and body until it has the answer.
/// </summary>
public interface ICustomerOrders
{
    /// <summary>
    /// Makes an order as <c>POST /api/orders</c> does, for the user of the request, who needs
    /// <see cref="InventoryPermissions.ReservationsCreate"/> and <see cref="InventoryPermissions.PriceView"/>: without the second the prices
    /// would be dropped, so the order is refused instead. The same key with the same body answers the order it made. The live signals of
    /// an order go out with it.
    /// </summary>
    Task<CustomerOrderResult> CreateAsync(NewCustomerOrder order, CancellationToken cancellationToken = default);

    /// <summary>Where these orders stand; unknown ids are left out. It asks for no permission and for no access to a location.</summary>
    Task<IReadOnlyDictionary<Guid, CustomerOrderState>> FindStatesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default);
}

/// <param name="Lines">A product named twice adds up on the order, and the last price stands.</param>
/// <param name="AcceptsCandidate">Takes a candidate (Aday) for a customer: the caller makes one of the card once the order exists.</param>
public sealed record NewCustomerOrder(
    string IdempotencyKey,
    Guid BranchId,
    Guid PartyId,
    IReadOnlyList<OperationLine> Lines,
    DateOnly? DeliveryDate = null,
    OrderPriority Priority = OrderPriority.Normal,
    string? Note = null,
    bool AcceptsCandidate = false);

/// <summary>The order, or why there is none.</summary>
public sealed record CustomerOrderResult(CustomerOrderState? Order, CustomerOrderRefusal? Refusal = null);

/// <param name="Status">400, 403 or 409, as the order's own endpoint would answer.</param>
/// <param name="Field">The field of <see cref="NewCustomerOrder"/> it is about, as <c>lines[2].quantity</c>.</param>
/// <param name="OrderExists">The key made its order before and only this caller is refused, so nothing kept beside it may be thrown away.</param>
public sealed record CustomerOrderRefusal(int Status, string Message, string? Field, bool OrderExists);

public sealed record CustomerOrderState(Guid Id, string Code, CustomerOrderStanding Standing);

public enum CustomerOrderStanding
{
    Open = 1,

    /// <summary>Delivered in full.</summary>
    Closed = 2,

    Cancelled = 3,
}
