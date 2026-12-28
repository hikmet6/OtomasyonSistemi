using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// What the database holds a transfer bound to a customer order to (T2-08, K1, K13): it names an order that exists, holds no
/// more than it asks for, and once there is one the version before is not reached again.
/// </summary>
public sealed class OrderTransferTableTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Transfer Row(TransferRoute route, string code, Guid? orderId) => new()
    {
        Id = Guid.CreateVersion7(), CompanyId = Guid.NewGuid(), Code = code, SourceBranchId = route.Source.Branch.Id, TargetBranchId = route.Target.Branch.Id,
        Status = TransferStatus.Preparing, OrderId = orderId,
    };

    private static TransferLine Line(Transfer transfer, decimal quantity, decimal allocated) => new()
    {
        Id = Guid.CreateVersion7(), TransferId = transfer.Id, LineNo = 1, ProductId = Guid.NewGuid(), Quantity = quantity, AllocatedQuantity = allocated,
    };

    private static Task<string?> SaveAsync(TransferRoute route, params object[] rows) => route.Source.InventoryAsync(async db =>
    {
        db.AddRange(rows);
        try
        {
            await db.SaveChangesAsync(Ct);
            return null;
        }
        catch (DbUpdateException exception)
        {
            return exception.InnerException!.Message;
        }
    });

    [Fact]
    public async Task A_bound_transfer_names_an_order_that_exists_and_holds_no_more_than_it_asks_for()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var order = await route.Target.WriteOrderAsync(Guid.NewGuid(), 5, 0);
        var (whole, over, below) = (Row(route, "TR-910001", order), Row(route, "TR-910002", order), Row(route, "TR-910003", order));

        // Two transfers of one order: a line may be asked for from two locations.
        Assert.Null(await SaveAsync(route, whole, Line(whole, 3, 3)));
        Assert.Contains("CK_TransferLines_Allocated", await SaveAsync(route, over, Line(over, 3, 3.001m)), StringComparison.Ordinal);
        Assert.Contains("CK_TransferLines_Allocated", await SaveAsync(route, below, Line(below, 3, -1)), StringComparison.Ordinal);
        Assert.Contains("FK_Transfers_Reservations_OrderId", await SaveAsync(route, Row(route, "TR-910004", Guid.NewGuid())), StringComparison.Ordinal);
        Assert.Equal(1, await ReportingModuleTests.ScalarAsync(factory,
            $"SELECT COUNT(*) FROM sys.indexes WHERE name = '{TransferModel.OrderIndex}' AND filter_definition = '([OrderId] IS NOT NULL)'"));
    }

    [Fact]
    public void The_numbers_of_the_history_are_the_ones_agreed() =>
        Assert.Equal([11, 12, 13], new[] { OrderEventKind.Requested, OrderEventKind.Arrived, OrderEventKind.RequestReleased }.Select(k => (int)k));

    [Fact]
    public async Task Transfers_from_before_ask_for_goods_without_holding_any_and_belong_to_no_order()
    {
        await using var own = new OtomasyonApiFactory();
        var route = await TransferRoute.CreateAsync(own);
        var product = await route.Source.BearingAsync();
        var id = (await route.OpenedAsync(new TransferProduct(product.Id, 2))).Header.Id;

        await TransferTableTests.MigrateAsync(own, "_AddTransferSurpluses");
        Assert.Equal(0, await ColumnsAsync(own));
        await TransferTableTests.MigrateAsync(own, null);

        Assert.Equal(2, await ColumnsAsync(own));
        Assert.Null((await route.Source.InventoryAsync(db => db.Transfers.AsNoTracking().SingleAsync(t => t.Id == id, Ct))).OrderId);
        var line = await route.Source.InventoryAsync(db => db.TransferLines.AsNoTracking().SingleAsync(l => l.TransferId == id, Ct));
        Assert.Equal((2m, 0m), (line.Quantity, line.AllocatedQuantity));
    }

    [Fact]
    public async Task Down_refuses_with_bound_transfers()
    {
        await using var own = new OtomasyonApiFactory();
        var route = await TransferRoute.CreateAsync(own);
        var order = await route.Target.WriteOrderAsync(Guid.NewGuid(), 5, 0);
        var transfer = Row(route, "TR-910001", order);
        transfer.Status = TransferStatus.Cancelled;
        Assert.Null(await SaveAsync(route, transfer));

        var refused = await Assert.ThrowsAsync<SqlException>(() => TransferTableTests.MigrateAsync(own, "_AddTransferSurpluses"));

        Assert.Equal((50007, 2), (refused.Number, await ColumnsAsync(own)));
    }

    private static Task<int> ColumnsAsync(OtomasyonApiFactory factory) => ReportingModuleTests.ScalarAsync(factory,
        "SELECT COUNT(*) FROM sys.columns WHERE (object_id = OBJECT_ID('inventory.Transfers') AND name = 'OrderId') " +
        "OR (object_id = OBJECT_ID('inventory.TransferLines') AND name = 'AllocatedQuantity')");
}
