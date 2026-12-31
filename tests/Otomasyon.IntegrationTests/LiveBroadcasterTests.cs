using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Otomasyon.Api.Live;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The broadcaster's loop on its own (issue 17, review 17 engine M-1, M-3, M-5): a full queue loses no topic and still
/// forces the access check; a connection that registered while an access change was being handled is read again at once;
/// a connection that does not take its message in time is cut without holding the others. A fake hub and a fake access
/// reader, the real clock; no database.
/// </summary>
public sealed class LiveBroadcasterTests
{
    private static readonly Guid Depo = Guid.NewGuid();

    private static readonly LiveAccess SeesStock = new(
        true, new HashSet<string>(StringComparer.Ordinal) { IdentityPermissions.Login, InventoryPermissions.StockView }, new HashSet<Guid> { Depo });

    private static readonly LiveAccess SeesNotifications = new(
        true, new HashSet<string>(StringComparer.Ordinal) { IdentityPermissions.Login, InventoryPermissions.ReservationsView }, new HashSet<Guid> { Depo });

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_full_queue_merges_a_topic_into_one_wide_signal_and_still_forces_the_access_check()
    {
        var world = new World(new LiveOptions { QueueCapacity = 1 });
        var connection = world.Connect("bir");

        world.Broadcaster.Publish(new LiveSignal(LiveTopic.Stock, [Guid.NewGuid()], [], [Depo]));
        world.Broadcaster.Publish(new LiveSignal(LiveTopic.Stock, [Guid.NewGuid()], [], [Depo]));
        world.Broadcaster.Publish(new LiveSignal(LiveTopic.Stock, [Guid.NewGuid()], [], [Depo]));
        world.Broadcaster.Publish(new LiveSignal(LiveTopic.Access, [], [], []));
        await using (await world.StartAsync())
        {
            await world.Hub.WaitForAsync(1);
            await Task.Delay(300, Ct);
        }

        var (to, sent) = Assert.Single(world.Hub.Sent);
        Assert.Equal(connection.Id, to);
        Assert.True(sent.Wide);
        Assert.Equal(LiveTopic.Stock, sent.Topic);
        Assert.True(world.Access.Reads > 0, "The overflowed access signal did not read the views again.");
    }

    /// <summary>A personal signal reaches that person's connections, on every device, and nobody else's (T2-13); also when the queue is full.</summary>
    [Theory]
    [InlineData(4096)]
    [InlineData(1)]
    public async Task A_personal_signal_reaches_only_that_users_connections(int capacity)
    {
        var world = new World(new LiveOptions { QueueCapacity = capacity });
        world.Access.View = SeesNotifications;
        var ayse = Guid.NewGuid();
        world.Connect("masa", user: ayse, access: SeesNotifications);
        world.Connect("telefon", user: ayse, access: SeesNotifications);
        world.Connect("baskasi", access: SeesNotifications);
        var blind = Guid.NewGuid();
        world.Connect("izinsiz", user: blind);

        world.Broadcaster.Publish(new LiveSignal(LiveTopic.Stock, [Guid.NewGuid()], [], [Depo]));
        world.Broadcaster.Publish(new LiveSignal(LiveTopic.Notifications, [], [], []) { OnlyUserId = ayse });
        world.Broadcaster.Publish(new LiveSignal(LiveTopic.Notifications, [], [], []) { OnlyUserId = blind });
        await using (await world.StartAsync())
        {
            await world.Hub.WaitForAsync(3);
            await Task.Delay(300, Ct);
        }

        Assert.Equal(["masa", "telefon"], world.Hub.Sent.Where(s => s.Signal.Topic == LiveTopic.Notifications).Select(s => s.To).Order());
    }

    [Fact]
    public async Task A_connection_that_registered_while_access_was_being_read_is_read_again_at_once()
    {
        var world = new World(new LiveOptions());
        var behind = world.Connections.Epoch;
        await using var running = await world.StartAsync();

        // The revoke's access signal is handled while the hub is still reading the newcomer's view.
        world.Broadcaster.Publish(new LiveSignal(LiveTopic.Access, [], [], []));
        await WaitUntilAsync(() => world.Connections.Epoch > behind);
        world.Access.View = LiveAccess.SignedOut;
        var newcomer = world.Connect("yeni", behind);

        await WaitUntilAsync(() => newcomer.Context.Aborted, TimeSpan.FromSeconds(3));
        Assert.False(world.Connections.Contains(newcomer.Id));
    }

    [Fact]
    public async Task A_connection_that_does_not_take_its_message_in_time_is_cut_and_the_others_still_receive()
    {
        var world = new World(new LiveOptions { SendTimeoutSeconds = 0.3 });
        var stuck = world.Connect("takili");
        var other = world.Connect("diger");
        world.Hub.Stuck.Add(stuck.Id);
        await using var running = await world.StartAsync();

        world.Broadcaster.Publish(new LiveSignal(LiveTopic.Stock, [Guid.NewGuid()], [], [Depo]));

        await world.Hub.WaitForAsync(1);
        Assert.Equal(other.Id, Assert.Single(world.Hub.Sent).To);
        await WaitUntilAsync(() => stuck.Context.Aborted, TimeSpan.FromSeconds(3));
        Assert.False(world.Connections.Contains(stuck.Id));
        Assert.True(world.Connections.Contains(other.Id));
    }

    [Fact]
    public async Task A_view_that_cannot_be_read_is_tried_again_at_the_sweep_not_on_every_turn()
    {
        // A database outage: one failed read (and one warning) per identity until the sweep, not one a second (review 17
        // fix round N-8). The connection still receives nothing while its view is old (fail closed).
        var world = new World(new LiveOptions());
        world.Access.Fails = true;
        world.Connect("kesik", world.Connections.Epoch - 1);
        await using (await world.StartAsync())
        {
            await WaitUntilAsync(() => world.Access.Reads > 0);
            await Task.Delay(TimeSpan.FromSeconds(2.5), Ct);
        }

        Assert.Equal(1, world.Access.Reads);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan? timeout = null)
    {
        var until = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "The condition did not come true in time.");
            await Task.Delay(20, Ct);
        }
    }

    private sealed class World
    {
        public World(LiveOptions options)
        {
            var services = new ServiceCollection();
            services.AddScoped<ILiveAccess>(_ => Access);
            Broadcaster = new LiveBroadcaster(
                new FixedOptions(options), Connections, Hub, services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
                TimeProvider.System, NullLogger<LiveBroadcaster>.Instance);
        }

        public LiveConnections Connections { get; } = new();

        public FakeHub Hub { get; } = new();

        public FakeAccess Access { get; } = new();

        public LiveBroadcaster Broadcaster { get; }

        public (string Id, FakeContext Context) Connect(string id, long? epoch = null, Guid? user = null, LiveAccess? access = null)
        {
            var context = new FakeContext(id);
            var now = TimeProvider.System.GetUtcNow();
            Connections.Add(new LiveConnection(
                id, new LiveIdentity(user ?? Guid.NewGuid(), Guid.NewGuid(), id), context, access ?? SeesStock, now, now.AddHours(1), epoch ?? Connections.Epoch));
            return (id, context);
        }

        public async Task<IAsyncDisposable> StartAsync()
        {
            await Broadcaster.StartAsync(Ct);
            return new Stopper(Broadcaster);
        }

        private sealed class Stopper(LiveBroadcaster broadcaster) : IAsyncDisposable
        {
            public async ValueTask DisposeAsync()
            {
                using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await broadcaster.StopAsync(patience.Token);
            }
        }
    }

    private sealed class FixedOptions(LiveOptions value) : IOptionsMonitor<LiveOptions>
    {
        public LiveOptions CurrentValue => value;

        public LiveOptions Get(string? name) => value;

        public IDisposable? OnChange(Action<LiveOptions, string?> listener) => null;
    }

    private sealed class FakeAccess : ILiveAccess
    {
        private int reads;

        public LiveAccess View { get; set; } = SeesStock;

        public bool Fails { get; set; }

        public int Reads => Volatile.Read(ref reads);

        public Task<LiveIdentity?> IdentifyAsync(CancellationToken cancellationToken) => Task.FromResult<LiveIdentity?>(null);

        public Task<LiveAccess> ReadAsync(LiveIdentity identity, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref reads);
            return Fails ? throw new InvalidOperationException("The database is down.") : Task.FromResult(View);
        }
    }

    private sealed class FakeContext(string id) : HubCallerContext
    {
        private volatile bool aborted;

        public bool Aborted => aborted;

        public override string ConnectionId => id;

        public override string? UserIdentifier => null;

        public override ClaimsPrincipal? User => null;

        public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();

        public override IFeatureCollection Features { get; } = new FeatureCollection();

        public override CancellationToken ConnectionAborted => CancellationToken.None;

        public override void Abort() => aborted = true;
    }

    private sealed class FakeHub : IHubContext<LiveHub>, IHubClients
    {
        private readonly ConcurrentQueue<(string To, LiveSignal Signal)> sent = new();

        public ConcurrentBag<string> Stuck { get; } = [];

        public IReadOnlyList<(string To, LiveSignal Signal)> Sent => [.. sent];

        public IHubClients Clients => this;

        public IGroupManager Groups => throw new NotSupportedException();

        public async Task WaitForAsync(int count)
        {
            var until = DateTime.UtcNow.AddSeconds(5);
            while (sent.Count < count)
            {
                Assert.True(DateTime.UtcNow < until, "Nothing was sent in time.");
                await Task.Delay(20, Ct);
            }
        }

        ISingleClientProxy IHubClients.Client(string connectionId) => new Proxy(this, connectionId);

        IClientProxy IHubClients<IClientProxy>.Client(string connectionId) => new Proxy(this, connectionId);

        IClientProxy IHubClients<IClientProxy>.All => throw new NotSupportedException();

        IClientProxy IHubClients<IClientProxy>.AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();

        IClientProxy IHubClients<IClientProxy>.Clients(IReadOnlyList<string> connectionIds) => throw new NotSupportedException();

        IClientProxy IHubClients<IClientProxy>.Group(string groupName) => throw new NotSupportedException();

        IClientProxy IHubClients<IClientProxy>.GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();

        IClientProxy IHubClients<IClientProxy>.Groups(IReadOnlyList<string> groupNames) => throw new NotSupportedException();

        IClientProxy IHubClients<IClientProxy>.User(string userId) => throw new NotSupportedException();

        IClientProxy IHubClients<IClientProxy>.Users(IReadOnlyList<string> userIds) => throw new NotSupportedException();

        private sealed class Proxy(FakeHub hub, string id) : ISingleClientProxy
        {
            public async Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
            {
                if (hub.Stuck.Contains(id))
                {
                    // A suspended phone with a live socket: the send waits until it is given up.
                    await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken);
                }

                hub.sent.Enqueue((id, (LiveSignal)args[0]!));
            }

            public Task<T> InvokeCoreAsync<T>(string method, object?[] args, CancellationToken cancellationToken) => throw new NotSupportedException();
        }
    }
}
