using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The after-commit hooks (17's live updates) never turn a committed posting into a failure: neither a hook that is
/// cancelled or throws, nor a live publisher that throws.
/// </summary>
public sealed class StockPostedHandlerTests(FailingHandlerApiFactory factory) : IClassFixture<FailingHandlerApiFactory>
{
    [Fact]
    public async Task A_hook_that_is_cancelled_or_throws_after_commit_leaves_the_posting_posted()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var before = factory.Calls;

        var entry = await world.PostAsync(new PostingRequest(
            MovementKind.Receipt, [new PostingLine(product.Id, 2, To: new StockTarget(world.Bin("A-01").Id), Batch: world.Bought())]));

        Assert.True(entry.Succeeded, entry.Failure?.Message);
        Assert.Equal(2m, await world.QuantityAsync(product.Id, "A-01"));
        Assert.Equal(2, factory.Calls - before);
    }

    [Fact]
    public async Task A_live_publisher_that_throws_leaves_the_posting_posted()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var before = factory.LiveCalls;

        var entry = await world.PostAsync(new PostingRequest(
            MovementKind.Receipt, [new PostingLine(product.Id, 3, To: new StockTarget(world.Bin("A-01").Id), Batch: world.Bought())]));

        Assert.True(entry.Succeeded, entry.Failure?.Message);
        Assert.Equal(3m, await world.QuantityAsync(product.Id, "A-01"));
        Assert.True(factory.LiveCalls > before, "The stock posting did not publish a live signal.");
    }
}

/// <summary>The API with two hooks after every posting (one cancelled, one failing) and a live publisher that throws.</summary>
public sealed class FailingHandlerApiFactory : OtomasyonApiFactory
{
    private int calls;
    private int liveCalls;

    public int Calls => calls;

    public int LiveCalls => liveCalls;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IStockPostedHandler>(new FailingHandler(this, new OperationCanceledException("Bağlantı kapandı.")));
            services.AddSingleton<IStockPostedHandler>(new FailingHandler(this, new InvalidOperationException("Hub yok.")));
            services.Replace(ServiceDescriptor.Singleton<ILiveSignals>(new ThrowingSignals(this)));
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

    private sealed class ThrowingSignals(FailingHandlerApiFactory owner) : ILiveSignals
    {
        public void Publish(LiveSignal signal, LivePace pace = LivePace.Normal)
        {
            // Only the stock signal fails: signing in (a device signal) must still work for the test to start.
            if (signal.Topic == LiveTopic.Stock)
            {
                Interlocked.Increment(ref owner.liveCalls);
                throw new InvalidOperationException("Yayıncı kapalı.");
            }
        }
    }
}
