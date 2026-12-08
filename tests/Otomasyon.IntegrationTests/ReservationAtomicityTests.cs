using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A reservation's header and its Reserve movement commit or roll back together (review 11, I1 and M5): an exception, a
/// cancelled request or a refusal never leaves a header behind, and a concurrent send of the same key never splits them.
/// </summary>
public sealed class ReservationAtomicityTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string Trigger = "TR_Test_ReservationLines";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<List<Reservation>> RowsAsync(Guid partyId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Reservations.AsNoTracking().Where(r => r.PartyId == partyId).ToListAsync(Ct);
    }

    /// <summary>A trigger that runs <paramref name="body"/> when a ledger line of the product is written, inside the posting's transaction.</summary>
    private async Task<IAsyncDisposable> TriggerAsync(Guid productId, string body)
    {
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            // Test-only DDL from a Guid and constant text.
            var sql = $"CREATE TRIGGER [inventory].[{Trigger}] ON [inventory].[StockMovementLines] AFTER INSERT AS "
                + $"IF EXISTS (SELECT 1 FROM inserted WHERE ProductId = '{productId}') BEGIN {body} END";
            await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Database.ExecuteSqlRawAsync(sql, Ct);
        }

        return new Dropper(factory);
    }

    [Fact]
    public async Task A_posting_that_throws_after_the_header_leaves_no_document_and_no_stock_change()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 5);
        var request = StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 2));

        await using (await TriggerAsync(product.Id, "THROW 50000, 'test failure', 1;"))
        {
            await Assert.ThrowsAnyAsync<Exception>(() =>
                AsUser.RunAsync(factory, world.AdminId, sp => sp.GetRequiredService<ReservationService>().CreateAsync(request, Ct)));
        }

        Assert.Empty(await RowsAsync(customer.Id));
        Assert.Equal(5m, await world.QuantityAsync(product.Id, "AA01"));

        // The same form, sent again once the fault is gone, opens the reservation in full.
        var opened = await world.Admin.ReservedAsync(request);
        Assert.Equal(2m, Assert.Single(opened.Reservation.Lines).Remaining);
        Assert.Single(await RowsAsync(customer.Id));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task A_request_cancelled_during_the_posting_leaves_no_document()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 5);
        var request = StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 2));

        await using (await TriggerAsync(product.Id, "WAITFOR DELAY '00:00:05';"))
        {
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            cancel.CancelAfter(TimeSpan.FromMilliseconds(700));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                AsUser.RunAsync(factory, world.AdminId, sp => sp.GetRequiredService<ReservationService>().CreateAsync(request, cancel.Token)));
        }

        Assert.Empty(await RowsAsync(customer.Id));
        Assert.Equal(5m, await world.QuantityAsync(product.Id, "AA01"));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task A_user_who_may_only_look_at_the_location_is_refused_before_a_code_is_taken()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 10);
        var viewer = await world.OperatorAsync([InventoryPermissions.ReservationsCreate, InventoryPermissions.StockView], BranchAccessLevel.View);

        var before = await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 1)));
        for (var i = 0; i < 3; i++)
        {
            using var refused = await viewer.ReserveAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 1)));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        var after = await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 1)));

        Assert.Equal(Number(before.Reservation.Header.Code) + 1, Number(after.Reservation.Header.Code));
        Assert.Equal(2, (await RowsAsync(customer.Id)).Count);
        Assert.Equal(8m, await world.QuantityAsync(product.Id, "AA01"));
    }

    [Fact]
    public async Task One_key_sent_twice_at_once_where_one_fails_never_splits_the_header_from_its_movement()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var first = await world.Admin.CreatePartyAsync(isSupplier: false);
        var second = await world.Admin.CreatePartyAsync(isSupplier: false);
        for (var round = 0; round < 10; round++)
        {
            var product = await world.BearingAsync();
            await world.ReceiveAsync(product.Id, "AA01", 1);
            var key = StockOperationTestData.NewKey();
            var failing = new CreateReservationRequest(key, world.Branch.Id, first.Id, null, null, [new OperationLine(product.Id, 5)]);
            var passing = new CreateReservationRequest(key, world.Branch.Id, second.Id, null, null, [new OperationLine(product.Id, 1)]);

            var statuses = await StartLine.RunAsync(2, async i =>
            {
                using var response = await world.Admin.ReserveAsync(i == 0 ? failing : passing);
                return response.StatusCode;
            });

            Assert.Contains(HttpStatusCode.Created, statuses);
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            var id = ReservationRules.IdFor(await CompanyIdAsync(db), key);
            var header = await db.Reservations.AsNoTracking().SingleAsync(r => r.Id == id, Ct);
            var movement = await db.StockMovements.AsNoTracking().SingleAsync(m => m.DocumentKind == DocumentKind.Reservation && m.DocumentId == id, Ct);
            Assert.Equal((second.Id, (Guid?)second.Id), (header.PartyId, movement.PartyId));
            await world.AssertLedgerMatchesBalancesAsync(product.Id);
        }

        Assert.Empty(await RowsAsync(first.Id));
    }

    private static async Task<Guid> CompanyIdAsync(InventoryDbContext db) =>
        await db.Bins.AsNoTracking().Select(b => b.CompanyId).FirstAsync(Ct);

    private static int Number(string code) => int.Parse(code["AYR-".Length..], System.Globalization.CultureInfo.InvariantCulture);

    private sealed class Dropper(OtomasyonApiFactory factory) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Database.ExecuteSqlRawAsync(
                $"DROP TRIGGER IF EXISTS [inventory].[{Trigger}]");
        }
    }
}
