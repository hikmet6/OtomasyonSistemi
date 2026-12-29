using System.Data.Common;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A counter that hangs up right after its order for the depot's goods was written (T2-08, K10): the order stands, so the depot
/// gets its pick list and is told, as if somebody had waited for the answer.
/// </summary>
public sealed class CallerGoneTests(CallerGoneTests.CommitFactory factory) : IClassFixture<CallerGoneTests.CommitFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_depot_gets_the_list_and_is_told_though_the_counter_hung_up()
    {
        var admin = await factory.AdministratorAsync();
        var route = await TransferRoute.CreateAsync(factory, admin.Http);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 10);
        var customer = await route.Target.Admin.CreatePartyAsync(isSupplier: false);
        var form = OrderTestData.Order(route.Target, customer.Id, new OperationLine(product, 3)) with { SourceBranchId = route.Source.Branch.Id };
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        await Task.Delay(LiveListener.Quiet, Ct);
        var before = listener.Received.Count;

        using var gone = new CancellationTokenSource();
        factory.Hook.OnTheNextCommit(gone.Cancel);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => route.Target.Admin.PostAsJsonAsync("/api/orders", form, gone.Token));

        // Nobody has the answer: the signal says when the server is done.
        await Task.Delay(LiveListener.Quiet * 2, Ct);
        var transfer = await route.Source.InventoryAsync(db => db.Transfers.AsNoTracking().SingleAsync(t => t.SourceBranchId == route.Source.Branch.Id, Ct));
        var list = await route.Source.InventoryAsync(db => db.PickLists.AsNoTracking().SingleOrDefaultAsync(l => l.SourceDocumentId == transfer.Id, Ct));
        Assert.True(list is { ClosedAt: null }, "The depot has no open pick list.");
        var told = listener.Received.Skip(before).ToList();
        Assert.Contains(told, s => s.Topic == LiveTopic.Transfers && s.TouchesBranch(route.Source.Branch.Id) && s.TouchesBranch(route.Target.Branch.Id));
        Assert.Contains(told, s => s.Topic == LiveTopic.Picking && LiveMatch.Concerns(s, route.Source.Branch.Id));
        Assert.Contains(told, s => s.Topic == LiveTopic.Stock && LiveMatch.Concerns(s, route.Source.Branch.Id));
        Assert.Contains(told, s => s.Topic == LiveTopic.Reservations && LiveMatch.Concerns(s, route.Target.Branch.Id));
        Assert.Equal(7m, (await route.AssertAllocationsAsync(product)).Source);
    }

    /// <summary>Runs an action once, right after a transaction of the inventory was committed.</summary>
    public sealed class CommitHook : DbTransactionInterceptor
    {
        private Action? next;

        public void OnTheNextCommit(Action action) => next = action;

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            Interlocked.Exchange(ref next, null)?.Invoke();
            return Task.CompletedTask;
        }
    }

    /// <summary>The API with <see cref="Hook"/> on the inventory context, and a live hub to listen to.</summary>
    public sealed class CommitFactory : LiveHubApiFactory
    {
        public CommitHook Hook { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.ConfigureDbContext<InventoryDbContext>((_, options) => options.AddInterceptors(Hook)));
        }
    }
}
