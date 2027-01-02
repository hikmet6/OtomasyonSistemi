using System.Security.Claims;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Auth;
using Otomasyon.Web.Ui.Equivalence;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Jobs;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Notifications;
using Otomasyon.Web.Ui.Pending;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The top bar's location and the start of Bekleyen İşler per user (issue 16b fix round, review engine M2 and platform
/// M3, M4, M8): another user or a sign-out leaves nothing of the previous user on screen and asks nothing with their
/// permissions; a failed read of the locations is tried again; a screen's choice outside the top bar's locations moves
/// neither the counts nor the caption. Pure, with fake clients.
/// </summary>
public sealed class ShellLocationTests
{
    private static readonly StockBranchSummary Depo = new(Guid.NewGuid(), "DEPO1", "Depo");

    private static readonly StockBranchSummary Magaza = new(Guid.NewGuid(), "MAGAZA", "Mağaza");

    [Fact]
    public async Task Signing_out_leaves_nothing_of_the_user_on_screen()
    {
        var world = new World { Device = new CurrentDeviceResponse(Guid.NewGuid(), "Tezgâh", Channels.Phone, null) };
        var shell = world.Shell();
        await shell.StartAsync(User("yonetici", InventoryPermissions.StockView, InventoryPermissions.BinsView, InventoryPermissions.CountsView));
        Assert.NotEmpty(world.Pending.Rows);
        Assert.NotNull(shell.DeviceLine);

        shell.Stop();

        Assert.Empty(shell.Branches);
        Assert.Null(shell.Current);
        Assert.Null(shell.DeviceLine);
        Assert.Empty(world.Pending.Rows);
        Assert.Equal(0, world.Pending.Total);
        Assert.False(world.Pending.Loaded);
    }

    /// <summary>T2-13: the notifications start with the person, whatever they may see, and go with them.</summary>
    [Fact]
    public async Task The_notifications_start_with_the_user_and_nothing_of_them_stays_after_sign_out()
    {
        var world = new World();
        world.Notifications.Items = [NotificationDesk.Item(1)];
        var shell = world.Shell();
        await shell.StartAsync(User("satis"));
        Assert.Equal(1, world.Feed.Unread);

        world.Transport.Send(LiveSignal.Everything(LiveTopic.Notifications));
        world.Clock.Advance(TimeSpan.FromSeconds(1));
        await world.Feed.Idle();
        Assert.Equal(2, world.Notifications.Asked("summary"));

        shell.Stop();
        world.Transport.Send(LiveSignal.Everything(LiveTopic.Notifications));
        world.Clock.Advance(TimeSpan.FromSeconds(1));
        await world.Feed.Idle();

        Assert.Equal((false, null), (world.Feed.Loaded, world.Feed.Unread));
        Assert.Empty(world.Feed.Latest);
        Assert.Equal(2, world.Notifications.Asked("summary"));
    }

    [Fact]
    public async Task Another_user_never_sees_the_notifications_of_the_first()
    {
        var world = new World();
        world.Notifications.Items = [NotificationDesk.Item(1)];
        var shell = world.Shell();
        await shell.StartAsync(User("yonetici"));
        var gate = world.Notifications.Gates["summary"] = new TaskCompletionSource();
        var late = world.Feed.RefreshAsync();
        world.Notifications.Items = [];

        await shell.StartAsync(User("satis"));
        gate.SetResult();
        await late;

        Assert.Equal((true, 0), (world.Feed.Loaded, world.Feed.Unread));
        Assert.Empty(world.Feed.Latest);
    }

    [Fact]
    public async Task Live_signals_read_bekleyen_isler_again_while_the_user_is_signed_in_and_not_after()
    {
        var world = new World();
        var shell = world.Shell();
        await shell.StartAsync(User("yonetici", InventoryPermissions.StockView, InventoryPermissions.BinsView, InventoryPermissions.CountsView));
        var reads = world.CountBranches.Count;

        world.Transport.Send(LiveSignal.Everything(LiveTopic.Counts));
        world.Clock.Advance(TimeSpan.FromSeconds(1));
        await world.Pending.Idle();
        Assert.Equal(reads + 1, world.CountBranches.Count);

        shell.Stop();
        world.Transport.Send(LiveSignal.Everything(LiveTopic.Counts));
        world.Clock.Advance(TimeSpan.FromSeconds(1));
        await world.Pending.Idle();
        Assert.Equal(reads + 1, world.CountBranches.Count);
    }

    [Fact]
    public async Task Another_user_starts_with_nothing_of_the_first_and_never_reads_with_their_permissions()
    {
        var world = new World();
        var shell = world.Shell();
        await shell.StartAsync(User("yonetici", InventoryPermissions.StockView, InventoryPermissions.BinsView, InventoryPermissions.CountsView, IdentityPermissions.DevicesView));
        Assert.Contains(world.Pending.Rows, r => r.Source.Key == "cihaz-onay");
        var gate = new TaskCompletionSource();
        world.BranchGate = gate;

        var second = shell.StartAsync(User("satis", InventoryPermissions.StockView));
        Assert.Empty(world.Pending.Rows);
        Assert.Null(shell.DeviceLine);
        Assert.Empty(shell.Branches);
        var devicesBefore = world.DeviceCalls;
        await world.Pending.RefreshAsync();
        gate.SetResult();
        await second;
        await world.Pending.Idle();

        Assert.Equal(devicesBefore, world.DeviceCalls);
        Assert.Empty(world.Pending.Rows);
    }

    [Fact]
    public async Task Renders_during_a_start_ask_each_endpoint_once()
    {
        var gate = new TaskCompletionSource();
        var world = new World { BranchGate = gate };
        var shell = world.Shell();
        var user = User("yonetici", InventoryPermissions.StockView, InventoryPermissions.BinsView, InventoryPermissions.CountsView);

        var starts = Enumerable.Range(0, 7).Select(_ => shell.StartAsync(user)).ToList();
        gate.SetResult();
        await Task.WhenAll(starts);
        await shell.StartAsync(user);

        Assert.Equal(1, world.BranchCalls);
        Assert.Equal(1, world.CurrentDeviceCalls);
        Assert.Equal([Depo, Magaza], shell.Branches);
    }

    [Fact]
    public async Task A_start_whose_user_signed_out_meanwhile_changes_nothing()
    {
        var gate = new TaskCompletionSource();
        var world = new World { BranchGate = gate, Device = new CurrentDeviceResponse(Guid.NewGuid(), "Tezgâh", Channels.Phone, null) };
        var shell = world.Shell();
        var first = shell.StartAsync(User("yonetici", InventoryPermissions.StockView, InventoryPermissions.BinsView, InventoryPermissions.CountsView, IdentityPermissions.DevicesView));

        shell.Stop();
        world.Device = new CurrentDeviceResponse(Guid.NewGuid(), "Depo telefonu", Channels.Phone, null);
        await shell.StartAsync(User("satis", InventoryPermissions.StockView, InventoryPermissions.BinsView, InventoryPermissions.CountsView));
        gate.SetResult();
        await first;
        await world.Pending.RefreshAsync();

        Assert.Equal("Cihaz: Depo telefonu · Telefon", shell.DeviceLine);
        Assert.Equal(0, world.DeviceCalls);
        Assert.Equal(["sayim-acik"], world.Pending.Rows.Select(r => r.Source.Key));
    }

    [Fact]
    public async Task A_failed_read_of_the_locations_is_tried_again()
    {
        var world = new World { BranchesFail = true };
        var shell = world.Shell();
        var user = User("yonetici", InventoryPermissions.StockView);
        await shell.StartAsync(user);
        Assert.Empty(shell.Branches);

        world.BranchesFail = false;
        await shell.StartAsync(user);
        await shell.StartAsync(user);

        Assert.Equal([Depo, Magaza], shell.Branches);
        Assert.Equal(2, world.BranchCalls);
    }

    [Fact]
    public async Task A_screens_choice_among_the_top_bars_locations_moves_the_counts_and_the_caption()
    {
        var world = new World();
        var shell = world.Shell();
        await shell.StartAsync(User("yonetici", InventoryPermissions.StockView, InventoryPermissions.BinsView, InventoryPermissions.CountsView));

        world.Location.Remember(Magaza.BranchId);
        await world.Pending.Idle();

        Assert.Equal(Magaza.BranchId, shell.Current);
        Assert.Equal("Mağaza (MAGAZA)", shell.Title);
        Assert.Equal(Magaza.BranchId, world.Pending.BranchId);
    }

    /// <summary>The browser never says whether it kept the choice: the caption and the counts go to the new location at once all the same.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_choice_moves_the_top_bar_before_the_browser_kept_it(bool inTheBar)
    {
        var world = new World();
        var shell = world.Shell();
        await shell.StartAsync(User("yonetici", InventoryPermissions.StockView, InventoryPermissions.BinsView, InventoryPermissions.CountsView));
        world.Store.Writing = new TaskCompletionSource().Task;

        if (inTheBar)
        {
            shell.Choose(Magaza.BranchId);
        }
        else
        {
            world.Location.Remember(Magaza.BranchId);
        }

        Assert.Equal("Mağaza (MAGAZA)", shell.Title);
        Assert.Equal(Magaza.BranchId, world.Pending.BranchId);
    }

    [Fact]
    public async Task A_screens_choice_outside_the_top_bars_locations_moves_neither_the_counts_nor_the_caption()
    {
        var world = new World();
        var shell = world.Shell();
        await shell.StartAsync(User("telefon", InventoryPermissions.ReservationsView));
        Assert.Equal([null], world.OrderBranches);

        world.Location.Remember(Depo.BranchId);
        await world.Pending.Idle();

        Assert.Null(shell.Current);
        Assert.Equal(ShellLocation.AllLocations, shell.Title);
        Assert.Null(world.Pending.BranchId);
        Assert.Equal([null], world.OrderBranches);
    }

    private static ClaimsPrincipal User(string name, params string[] permissions) =>
        new(new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, name), .. permissions.Select(p => new Claim(UserClaims.Permission, p))], "test"));

    private sealed class World
    {
        private LiveUpdates? live;

        public World()
        {
            Pending = new PendingWork(
                Fake.Of<IOrdersClient>((_, args) =>
                {
                    OrderBranches.Add((Guid?)args[0]);
                    return Task.FromResult<object>(ApiResult<OrderSummary>.Success(new(0, 0)));
                }),
                Fake.Of<ICountsClient>(Counts),
                Fake.Of<IIdentityAdminClient>(Devices),
                Fake.Of<IEquivalenceClient>((_, _) => throw new InvalidOperationException("Not asked in these tests.")),
                Fake.Of<IReceiptsClient>((_, _) => throw new InvalidOperationException("Not asked in these tests.")),
                Fake.Of<IPutawayClient>((_, _) => throw new InvalidOperationException("Not asked in these tests.")),
                Fake.Of<ITransfersClient>((_, _) => throw new InvalidOperationException("Not asked in these tests.")),
                Fake.Of<IPutBackClient>((_, _) => throw new InvalidOperationException("Not asked in these tests.")),
                Fake.Of<IJobsClient>((_, _) => throw new InvalidOperationException("Not asked in these tests.")));
            Location = new LocationPreference(Store, new DeviceOnly(this));
            Feed = new NotificationFeed(Notifications);
        }

        /// <summary>What the browser keeps of the choices.</summary>
        public SlowStore Store { get; } = new();

        public NotificationDesk Notifications { get; } = new();

        public NotificationFeed Feed { get; }

        public ManualTimeProvider Clock { get; } = new();

        public FakeLiveTransport Transport { get; } = new();

        public LiveUpdates Live => live ??= new LiveUpdates(Transport, Clock);

        public PendingWork Pending { get; }

        public LocationPreference Location { get; }

        public CurrentDeviceResponse Device { get; set; } = new(null, null, Channels.None, null);

        public bool BranchesFail { get; set; }

        public TaskCompletionSource? BranchGate { get; set; }

        public int BranchCalls { get; private set; }

        public int DeviceCalls { get; private set; }

        public int CurrentDeviceCalls { get; private set; }


        public List<Guid?> CountBranches { get; } = [];

        public List<Guid?> OrderBranches { get; } = [];

        public ShellLocation Shell() =>
            new(Fake.Of<IStockClient>(Branches), Location, Pending, new DeviceOnly(this), new PendingLive(Live, Pending, Feed, Clock), Feed);

        private async Task<object> Branches(string method, object?[] args)
        {
            Assert.Equal(nameof(IStockClient.GetStockBranchesAsync), method);
            BranchCalls++;
            if (BranchGate is { } gate)
            {
                BranchGate = null;
                await gate.Task;
            }

            return BranchesFail
                ? ApiResult<IReadOnlyList<StockBranchSummary>>.Failed(["Sunucuya ulaşılamadı."])
                : ApiResult<IReadOnlyList<StockBranchSummary>>.Success([Depo, Magaza]);
        }

        private async Task<object> Counts(string method, object?[] args)
        {
            CountBranches.Add((Guid?)args[0]);
            await Task.Yield();
            return ApiResult<CountSummary>.Success(new CountSummary(Open: 2, PendingApproval: 0, Stale: 0));
        }

        private async Task<object> Devices(string method, object?[] args)
        {
            DeviceCalls++;
            await Task.Yield();
            IReadOnlyList<RegisteredDeviceSummary> devices =
                [new(Guid.NewGuid(), null, Channels.None, null, DeviceStatus.Pending, true, [], null, null, DateTimeOffset.UtcNow, null, null)];
            return ApiResult<IReadOnlyList<RegisteredDeviceSummary>>.Success(devices);
        }

        private sealed class DeviceOnly(World world) : ISearchClient
        {
            public Task<ApiResult<CurrentDeviceResponse>> GetCurrentDeviceAsync()
            {
                world.CurrentDeviceCalls++;
                return Task.FromResult(ApiResult<CurrentDeviceResponse>.Success(world.Device));
            }

            public Task<ApiResult<Otomasyon.Modules.Catalog.Contracts.SearchResponse>> SearchAsync(SearchQuery query, CancellationToken cancellationToken = default) =>
                throw new NotSupportedException();

            public Task<ApiResult<Otomasyon.Modules.Catalog.Contracts.SearchResolveResult>> ResolveAsync(string code, CancellationToken cancellationToken = default) =>
                throw new NotSupportedException();

            public Task<ApiResult<Otomasyon.Modules.Catalog.Contracts.ProductSummary>> GetProductAsync(Guid id) => throw new NotSupportedException();
        }
    }
}
