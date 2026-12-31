using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>The tables of the notifications (T2-13): what they refuse, and the way back.</summary>
public sealed class NotificationTableTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Notification Row(NotificationKind kind, Guid document, Guid branch, int sequence, Guid? movement = null) => new()
    {
        Kind = kind, DocumentKind = DocumentKind.Transfer, DocumentId = document, BranchId = branch, Sequence = sequence, MovementId = movement, CreatedAt = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task The_kinds_have_fixed_numbers()
    {
        await Task.CompletedTask;
        Assert.Equal(
            [("UrgentOrder", 1), ("IncomingTransfer", 2), ("ReceiptDiscrepancy", 3), ("CountApproval", 4), ("ArrivedGoods", 5)],
            Enum.GetValues<NotificationKind>().Select(k => (k.ToString(), (int)k)));
    }

    [Fact]
    public async Task Two_rows_with_one_sequence_break_the_unique_index()
    {
        var world = await StockWorld.CreateAsync(factory);
        var (document, branch) = (Guid.NewGuid(), Guid.NewGuid());
        Task<int> AddAsync(Notification row) => world.InventoryAsync(db =>
        {
            db.Notifications.Add(row);
            return db.SaveChangesAsync(Ct);
        });

        await AddAsync(Row(NotificationKind.UrgentOrder, document, branch, 1));
        await AddAsync(Row(NotificationKind.UrgentOrder, document, branch, 2));
        await AddAsync(Row(NotificationKind.UrgentOrder, document, Guid.NewGuid(), 1));
        await AddAsync(Row(NotificationKind.ArrivedGoods, document, branch, 1));
        var twice = await Assert.ThrowsAsync<DbUpdateException>(() => AddAsync(Row(NotificationKind.UrgentOrder, document, branch, 1)));
        Assert.True(ApiProblems.IsUniqueViolation(twice, NotificationModel.SequenceIndex));

        // A vehicle is told of once; a movement may be named by another kind.
        var movement = Guid.NewGuid();
        await AddAsync(Row(NotificationKind.IncomingTransfer, document, branch, 1, movement));
        await AddAsync(Row(NotificationKind.ArrivedGoods, document, branch, 2, movement));
        var vehicle = await Assert.ThrowsAsync<DbUpdateException>(() => AddAsync(Row(NotificationKind.IncomingTransfer, document, branch, 2, movement)));
        Assert.True(ApiProblems.IsUniqueViolation(vehicle, NotificationModel.DepartureIndex));
    }

    [Fact]
    public async Task Who_read_a_notification_goes_with_it()
    {
        var world = await StockWorld.CreateAsync(factory);
        var row = Row(NotificationKind.UrgentOrder, Guid.NewGuid(), world.Branch.Id, 1);
        await world.InventoryAsync(async db =>
        {
            db.Notifications.Add(row);
            await db.SaveChangesAsync(Ct);
            db.NotificationReads.Add(new NotificationRead { NotificationId = row.Id, UserId = world.AdminId, ReadAt = DateTimeOffset.UtcNow });
            return await db.SaveChangesAsync(Ct);
        });

        await world.InventoryAsync(db => db.Notifications.Where(n => n.Id == row.Id).ExecuteDeleteAsync(Ct));

        Assert.Equal(0, await world.InventoryAsync(db => db.NotificationReads.CountAsync(r => r.NotificationId == row.Id, Ct)));
    }

    /// <summary>The way back loses the notifications and nothing else; no document is told of again on the way up.</summary>
    [Fact]
    public async Task The_migration_goes_down_and_up()
    {
        await using var own = new OtomasyonApiFactory();
        var world = await StockWorld.CreateAsync(own, true, "A-01");
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var order = (await world.Admin.ReservedAsync(
            OrderTestData.Order(world, customer.Id, new OperationLine((await world.BearingAsync()).Id, 2)) with { Priority = OrderPriority.Urgent })).Order;
        Assert.Single(await world.NotificationsAsync());
        Task<int> TablesAsync() => ReportingModuleTests.ScalarAsync(own, "SELECT COUNT(*) FROM sys.tables WHERE name IN ('Notifications', 'NotificationReads')");

        await TransferTableTests.MigrateAsync(own, "_WidenDerivedPrices");
        Assert.Equal(0, await TablesAsync());
        await TransferTableTests.MigrateAsync(own, null);

        Assert.Equal(2, await TablesAsync());
        Assert.Empty(await world.NotificationsAsync());
        Assert.Equal(OrderPriority.Urgent, (await world.Admin.ReservationAsync(order.Header.Id)).Header.Priority);
    }
}
