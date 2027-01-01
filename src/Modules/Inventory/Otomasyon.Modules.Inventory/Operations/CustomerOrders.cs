using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>What the order's endpoint does around <see cref="CustomerOrderService"/>, for the other modules: the permissions before and the signals after.</summary>
internal sealed class CustomerOrders(
    CustomerOrderService orders, StockOperations operations, InventoryDbContext db, ICompanyDirectory company, IHttpContextAccessor http) : ICustomerOrders
{
    public const string NoCreateMessage = "Sipariş oluşturma yetkiniz yok.";

    public const string NoPriceMessage = "Fiyatları görme yetkiniz yok; sipariş fiyatlarıyla oluşturulamaz.";

    public async Task<CustomerOrderResult> CreateAsync(NewCustomerOrder order, CancellationToken cancellationToken = default)
    {
        var forbidden = !await operations.MayAsync(InventoryPermissions.ReservationsCreate) ? NoCreateMessage
            : !await operations.MayAsync(InventoryPermissions.PriceView) ? NoPriceMessage
            : null;
        if (forbidden is not null)
        {
            return await RefusedAsync(new OperationProblem(StatusCodes.Status403Forbidden, forbidden));
        }

        var request = new CreateOrderRequest(order.IdempotencyKey, order.BranchId, order.PartyId, null, order.Note, order.Lines)
        {
            Type = CustomerOrderType.Order, Priority = order.Priority, DeliveryDate = order.DeliveryDate,
        };
        var outcome = await orders.CreateAsync(request, cancellationToken, order.AcceptsCandidate);
        if (outcome.Problem is { } problem)
        {
            return await RefusedAsync(problem);
        }

        var made = outcome.Result!.Order;
        if (http.HttpContext is { } context)
        {
            LiveFilters.PublishOrder(context, made);
        }

        return new((await FindStatesAsync([made.Header.Id], CancellationToken.None))[made.Header.Id]);

        async Task<CustomerOrderResult> RefusedAsync(OperationProblem refused)
        {
            // The one refusal of the service that names no field and is about one.
            var field = refused.Field ?? (refused.Message == CustomerOrderService.NoChangeMessage ? "branchId" : null);
            var id = ReservationRules.IdFor(await company.GetCompanyIdAsync(cancellationToken), order.IdempotencyKey);
            return new(null, new(refused.Status, refused.Message, field, await db.CustomerOrders.AnyAsync(o => o.Id == id, cancellationToken)));
        }
    }

    public async Task<IReadOnlyDictionary<Guid, CustomerOrderState>> FindStatesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default) =>
        ids.Count == 0
            ? new Dictionary<Guid, CustomerOrderState>()
            : await db.CustomerOrders.AsNoTracking().Where(o => ids.Contains(o.Id))
                .Select(o => new CustomerOrderState(
                    o.Id, o.Code,
                    o.CancelledAt != null ? CustomerOrderStanding.Cancelled : o.ClosedAt != null ? CustomerOrderStanding.Closed : CustomerOrderStanding.Open))
                .ToDictionaryAsync(o => o.Id, cancellationToken);
}
