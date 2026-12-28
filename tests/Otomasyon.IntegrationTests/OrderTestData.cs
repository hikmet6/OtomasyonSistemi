using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Customer orders of T2-03 for the tests: the reservations of T1 as they lie in a database, and reads of the tables.</summary>
internal static class OrderTestData
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<T> InventoryAsync<T>(this StockWorld world, Func<InventoryDbContext, Task<T>> read)
    {
        await using var scope = world.Factory.Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<InventoryDbContext>());
    }

    /// <summary>
    /// Opens a reservation as T1 wrote it: an <c>AYR-</c> code and the kind Reservation in the ledger, with the form's key
    /// and body hash, so the same form sent again must still find it.
    /// </summary>
    public static async Task<Guid> OldReservationAsync(this StockWorld world, CreateOrderRequest form, string code) =>
        await AsUser.RunAsync(world.Factory, world.AdminId, async services =>
        {
            var operations = services.GetRequiredService<StockOperations>();
            var companyId = await services.GetRequiredService<ICompanyDirectory>().GetCompanyIdAsync(Ct);
            var id = ReservationRules.IdFor(companyId, form.IdempotencyKey!);
            var prepared = await operations.PrepareAsync(
                OperationRules.For(StockOperation.Reserve),
                new StockOperationRequest(form.IdempotencyKey, form.Lines, form.BranchId, form.PartyId, Note: form.Note),
                new DocumentRef(DocumentKind.Reservation, id), Ct, false);
            Assert.Null(prepared.Problem);
            var header = PostingDocumentHeader.Adding(
                (db, _, _) =>
                {
                    db.CustomerOrders.Add(new CustomerOrder
                    {
                        Id = id, CompanyId = companyId, Code = code, Type = CustomerOrderType.Reservation, DocumentKind = DocumentKind.Reservation,
                        BranchId = form.BranchId, PartyId = form.PartyId, ExpiresAt = IstanbulDate.Today(TimeProvider.System).AddDays(7), Note = form.Note,
                    });
                    return Task.CompletedTask;
                },
                OrderModel.PrimaryKey);
            var outcome = await operations.PostAsync(
                prepared.Value! with { Request = prepared.Value!.Request with { Fingerprint = "expiresAt:default", NewDocument = header } }, Ct);
            Assert.Null(outcome.Problem);
            return id;
        });

    /// <summary>
    /// Writes an open Sipariş straight into the tables: what each product wants and what it has allocated, the location's
    /// totals with it (the engine tests come before the order operations). Returns its id.
    /// </summary>
    public static Task<Guid> WriteOrderAsync(
        this StockWorld world, OrderPriority priority, DateOnly? delivery, params (Guid ProductId, decimal Quantity, decimal Allocated)[] lines) =>
        world.InventoryAsync(async db =>
        {
            var companyId = await db.Bins.Where(b => b.BranchId == world.Branch.Id).Select(b => b.CompanyId).FirstAsync(Ct);
            var order = new CustomerOrder
            {
                Id = Guid.CreateVersion7(), CompanyId = companyId, Code = await db.NextOrderCodeAsync(Ct), Type = CustomerOrderType.Order,
                DocumentKind = DocumentKind.CustomerOrder, Priority = priority, BranchId = world.Branch.Id, PartyId = Guid.NewGuid(), DeliveryDate = delivery,
            };
            db.CustomerOrders.Add(order);
            foreach (var (line, i) in lines.Select((l, i) => (l, i)))
            {
                db.OrderLines.Add(new CustomerOrderLine
                {
                    Id = Guid.CreateVersion7(), OrderId = order.Id, LineNo = i + 1, ProductId = line.ProductId, Quantity = line.Quantity, AllocatedQuantity = line.Allocated,
                });
                if (await db.ProductAllocations.FindAsync([line.ProductId, world.Branch.Id], Ct) is { } total)
                {
                    total.Quantity += line.Allocated;
                }
                else
                {
                    db.ProductAllocations.Add(new ProductAllocation { ProductId = line.ProductId, BranchId = world.Branch.Id, Quantity = line.Allocated });
                }
            }

            await db.SaveChangesAsync(Ct);
            return order.Id;
        });

    public static Task<Guid> WriteOrderAsync(this StockWorld world, Guid productId, decimal quantity, decimal allocated) =>
        world.WriteOrderAsync(OrderPriority.Normal, null, (productId, quantity, allocated));

    public static DateOnly Today => IstanbulDate.Today(TimeProvider.System);

    /// <summary>A form for an order at the world's location.</summary>
    public static CreateOrderRequest Order(StockWorld world, Guid customerId, params OperationLine[] lines) =>
        StockOperationTestData.Reservation(world, customerId, lines) with { Type = CustomerOrderType.Order };

    /// <summary>Opens an order of these products for a new customer.</summary>
    public static async Task<OrderDetail> OrderedAsync(this StockWorld world, params (Guid ProductId, decimal Quantity)[] lines)
    {
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        return (await world.Admin.ReservedAsync(Order(world, customer.Id, [.. lines.Select(l => new OperationLine(l.ProductId, l.Quantity))]))).Order;
    }

    /// <summary>Sends one of an order's operations: "quantities", "convert", "allocate", "cancel", "return", "deliver", "lines".</summary>
    public static Task<HttpResponseMessage> OrderActionAsync(this HttpClient client, Guid id, string action, object request) =>
        client.PostAsJsonAsync($"/api/orders/{id}/{action}", request, Ct);

    /// <summary>The order after one of its operations; fails the test unless it was written.</summary>
    public static async Task<OrderOperationResult> ActedAsync(this HttpClient client, Guid id, string action, object request)
    {
        using var response = await client.OrderActionAsync(id, action, request);
        return await StockOperationTestData.ReservationResultAsync(response);
    }

    /// <summary>What the only line of the order, or the one of the product, has: wanted, delivered, held, allocated, waiting, free.</summary>
    public static (decimal? Quantity, decimal Delivered, decimal Held, decimal Allocated, decimal Waiting, decimal Free) State(this OrderDetail order, Guid? productId = null)
    {
        var line = order.Lines.Single(l => productId is null || l.ProductId == productId);
        return (line.Quantity, line.Delivered, line.Remaining, line.Allocated, line.Waiting, line.Free);
    }

    /// <summary>Moves an order's delivery date behind the API, which takes no day that is gone.</summary>
    public static Task<int> MoveDeliveryAsync(this StockWorld world, Guid id, DateOnly day) =>
        world.InventoryAsync(db => db.CustomerOrders.Where(o => o.Id == id).ExecuteUpdateAsync(set => set.SetProperty(o => o.DeliveryDate, day), Ct));

    public static Task<CustomerOrder> OrderRowAsync(this StockWorld world, Guid id) =>
        world.InventoryAsync(db => db.CustomerOrders.AsNoTracking().SingleAsync(o => o.Id == id, Ct));

    public static Task<CustomerOrderLine> OrderLineAsync(this StockWorld world, Guid id, Guid productId) =>
        world.InventoryAsync(db => db.OrderLines.AsNoTracking().SingleAsync(l => l.OrderId == id && l.ProductId == productId, Ct));

    /// <summary>What the order has allocated of the product.</summary>
    public static async Task<decimal> AllocatedAsync(this StockWorld world, Guid id, Guid productId) =>
        (await world.OrderLineAsync(id, productId)).AllocatedQuantity;

    /// <summary>The order's history, the oldest first.</summary>
    public static Task<List<CustomerOrderEvent>> EventsAsync(this StockWorld world, Guid id) =>
        world.InventoryAsync(db => db.OrderEvents.AsNoTracking().Where(e => e.OrderId == id).OrderBy(e => e.CreatedAt).ThenBy(e => e.Id).ToListAsync(Ct));

    /// <summary>
    /// The invariants of every commit (K4, K7; T2-08, K2) for the products at the world's location: the total is what order
    /// lines have there and what bound transfers being prepared there have, it is no more than Raf + Gelenler, no other
    /// transfer has any, and no balance is below zero. Returns Satılabilir of each product.
    /// </summary>
    public static async Task<decimal[]> AssertAllocationsAsync(this StockWorld world, params Guid[] productIds)
    {
        var free = new decimal[productIds.Length];
        for (var i = 0; i < productIds.Length; i++)
        {
            var id = productIds[i];
            var (total, lines, transfers, quants) = await world.InventoryAsync(async db => (
                await db.ProductAllocations.Where(a => a.ProductId == id && a.BranchId == world.Branch.Id).Select(a => a.Quantity).SingleOrDefaultAsync(Ct),
                await (from l in db.OrderLines join o in db.CustomerOrders on l.OrderId equals o.Id where l.ProductId == id && o.BranchId == world.Branch.Id select l.AllocatedQuantity).SumAsync(Ct),
                await (from l in db.TransferLines join t in db.Transfers on l.TransferId equals t.Id where l.ProductId == id && t.SourceBranchId == world.Branch.Id
                       select new { l.AllocatedQuantity, IsBound = t.OrderId != null, t.Status }).ToListAsync(Ct),
                await db.StockQuants.AsNoTracking().Where(q => q.ProductId == id && q.BranchId == world.Branch.Id).ToListAsync(Ct)));
            var stock = quants.Where(q => q.BinKind is BinKind.Shelf or BinKind.Incoming).Sum(q => q.Quantity);
            Assert.All(transfers.Where(t => !t.IsBound || t.Status != TransferStatus.Preparing), t => Assert.Equal(0, t.AllocatedQuantity));
            Assert.Equal(lines + transfers.Sum(t => t.AllocatedQuantity), total);
            Assert.True(total <= stock, $"{total} allocated of {stock}");
            Assert.All(quants, q => Assert.True(q.Quantity >= 0));
            await world.AssertLedgerMatchesBalancesAsync(id);
            free[i] = stock - total;
        }

        return free;
    }
}
