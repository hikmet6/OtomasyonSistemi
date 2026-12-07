using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>The after-commit hooks (17's live updates) never turn a committed posting into a failure.</summary>
public sealed class StockPostedHandlerTests(FailingHandlerApiFactory factory) : IClassFixture<FailingHandlerApiFactory>
{
    [Fact]
    public async Task A_hook_that_is_cancelled_or_throws_after_commit_leaves_the_posting_posted()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();

        var entry = await world.PostAsync(new PostingRequest(
            MovementKind.Receipt, [new PostingLine(product.Id, 2, To: new StockTarget(world.Bin("A-01").Id), Batch: world.Bought())]));

        Assert.True(entry.Succeeded, entry.Failure?.Message);
        Assert.Equal(2m, await world.QuantityAsync(product.Id, "A-01"));
        Assert.Equal(2, factory.Calls);
    }
}

/// <summary>The API with two hooks after every posting: one cancelled, one failing.</summary>
public sealed class FailingHandlerApiFactory : OtomasyonApiFactory
{
    private int calls;

    public int Calls => calls;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IStockPostedHandler>(new FailingHandler(this, new OperationCanceledException("Bağlantı kapandı.")));
            services.AddSingleton<IStockPostedHandler>(new FailingHandler(this, new InvalidOperationException("Hub yok.")));
        });
    }

    private sealed class FailingHandler(FailingHandlerApiFactory owner, Exception failure) : IStockPostedHandler
    {
        public Task HandleAsync(StockPostedEvent posted, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref owner.calls);
            return Task.FromException(failure);
        }
    }
}
