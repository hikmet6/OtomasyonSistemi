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
                (db, _) =>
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
}
