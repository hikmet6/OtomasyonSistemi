using System.Data.Common;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A controlled receipt cancelled by another send after this one read it and before it looks at the discrepancies (SOLID-10
/// B-bug-2): the ones made void meanwhile are no decisions to undo, so this one answers with the cancelled receipt.
/// </summary>
public sealed class ReceiptCancelRaceTests(ReceiptCancelRaceTests.RaceFactory factory) : IClassFixture<ReceiptCancelRaceTests.RaceFactory>
{
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task A_receipt_cancelled_meanwhile_answers_with_the_cancelled_receipt(int came)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var receipt = await world.Admin.ControlledAsync(await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(bearing.Id, 4, came, 0)));
        var reason = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
        Task<HttpResponseMessage> CancelAsync() => world.Admin.CancelReceiptAsync(receipt.Id, new CancelReceiptRequest(reason.Id));
        var ran = false;
        factory.Hook.BeforeTheReasonIsRead(async () =>
        {
            using var other = await CancelAsync();
            Assert.Equal(HttpStatusCode.OK, other.StatusCode);
            ran = true;
        });

        using var answer = await CancelAsync();

        Assert.True(ran, "Nothing ran between the two reads.");
        var after = await ReceiptTestData.ReadAsync(answer);
        Assert.Equal((ReceiptStatus.Cancelled, DiscrepancyStatus.Void), (after.Status, after.Of(DiscrepancyType.Short).Status));
        Assert.Equal(0m, (await world.QuantsAsync(bearing.Id)).Sum(q => q.Quantity));
        await world.AssertLedgerMatchesBalancesAsync(bearing.Id);
    }

    /// <summary>Runs an action once, just before a reason is read: after the receipt was, before its discrepancies are.</summary>
    public sealed class ReasonHook : DbCommandInterceptor
    {
        private Func<Task>? next;

        public void BeforeTheReasonIsRead(Func<Task> action) => next = action;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("[inventory].[StockReasons]", StringComparison.Ordinal)
                && Interlocked.Exchange(ref next, null) is { } action)
            {
                await action();
            }

            return await base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    /// <summary>The API with <see cref="Hook"/> on the inventory context.</summary>
    public sealed class RaceFactory : OtomasyonApiFactory
    {
        public ReasonHook Hook { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.ConfigureDbContext<InventoryDbContext>((_, options) => options.AddInterceptors(Hook)));
        }
    }
}
