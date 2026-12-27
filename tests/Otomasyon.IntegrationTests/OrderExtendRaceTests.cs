using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// "Süreyi uzat" while someone else changes the same reservation (review T2-03 M2): what the rules were checked against
/// is what is written, so an order never gets a last day and a last day never goes back.
/// </summary>
public sealed class OrderExtendRaceTests(OrderExtendRaceTests.RaceFactory factory) : IClassFixture<OrderExtendRaceTests.RaceFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_reservation_turned_into_an_order_meanwhile_gets_no_last_day()
    {
        var (world, order) = await ReservedAsync();

        using var response = await ExtendMeanwhileAsync(world, order, 20, () =>
            world.Admin.ActedAsync(order.Header.Id, "convert", new ConvertOrderRequest(StockOperationTestData.NewKey(), order.Header.Version)));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var after = (await world.Admin.ReservationAsync(order.Header.Id)).Header;
        Assert.Equal((CustomerOrderType.Order, null), (after.Type, after.ExpiresAt));
    }

    [Fact]
    public async Task A_last_day_moved_further_meanwhile_is_not_taken_back()
    {
        var (world, order) = await ReservedAsync();

        using var response = await ExtendMeanwhileAsync(world, order, 10, async () =>
        {
            using var other = await ExtendAsync(world, order, 20);
            Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(OrderTestData.Today.AddDays(20), (await world.Admin.ReservationAsync(order.Header.Id)).Header.ExpiresAt);
    }

    private async Task<(StockWorld World, OrderDetail Order)> ReservedAsync()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "A-01", 5);
        return (world, (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 2)))).Order);
    }

    private static Task<HttpResponseMessage> ExtendAsync(StockWorld world, OrderDetail order, int days) =>
        world.Admin.PostAsJsonAsync($"/api/orders/{order.Header.Id}/extend", new ExtendOrderRequest(OrderTestData.Today.AddDays(days)), Ct);

    /// <summary>Extends, with <paramref name="meanwhile"/> between the check and the row being read for the write.</summary>
    private async Task<HttpResponseMessage> ExtendMeanwhileAsync(StockWorld world, OrderDetail order, int days, Func<Task> meanwhile)
    {
        var ran = false;
        factory.Hook.BeforeTheRowIsReadToWrite(async () =>
        {
            ran = true;
            await meanwhile();
        });
        var response = await ExtendAsync(world, order, days);
        Assert.True(ran, "Nothing ran between the check and the write.");
        return response;
    }

    /// <summary>Runs an action once, just before the reservation's row is loaded for the write, as another user's request would.</summary>
    public sealed class ReadHook : DbCommandInterceptor
    {
        private Func<Task>? _next;

        private int _reads;

        public void BeforeTheRowIsReadToWrite(Func<Task> action) => (_next, _reads) = (action, 0);

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            // Every read of the one row asks for two (SingleAsync): two for the check, then the one for the write.
            if (command.CommandText.StartsWith("SELECT TOP(2)", StringComparison.Ordinal)
                && command.CommandText.Contains("[inventory].[Reservations]", StringComparison.Ordinal)
                && _next is not null && Interlocked.Increment(ref _reads) == 3
                && Interlocked.Exchange(ref _next, null) is { } action)
            {
                await action();
            }

            return await base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    /// <summary>The API with <see cref="Hook"/> on the inventory context.</summary>
    public sealed class RaceFactory : OtomasyonApiFactory
    {
        public ReadHook Hook { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.ConfigureDbContext<InventoryDbContext>((_, options) => options.AddInterceptors(Hook)));
        }
    }
}
