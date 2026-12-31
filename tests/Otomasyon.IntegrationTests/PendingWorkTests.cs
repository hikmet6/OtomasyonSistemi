using System.Reflection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.Web.Ui.Equivalence;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Jobs;
using Otomasyon.Web.Ui.Navigation;
using Otomasyon.Web.Ui.Pending;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Bekleyen İşler (issue 16b, K5): one service counts what waits for the user, from the endpoints that exist today; the
/// home panel, the bell and Görevler read it. Pure, with fake clients.
/// </summary>
public sealed class PendingWorkTests
{
    private static readonly Guid Depo = Guid.NewGuid();

    private static readonly string[] Everything =
    [
        InventoryPermissions.ReservationsView, InventoryPermissions.CountsView, InventoryPermissions.BinsView, InventoryPermissions.StockView, InventoryPermissions.CountsApprove,
        IdentityPermissions.DevicesView, CatalogPermissions.EquivalenceView,
    ];

    /// <summary>Who may open Raf Sayımı: the screen reads the shelves and the stock too.</summary>
    private static readonly string[] CountReader = [InventoryPermissions.CountsView, InventoryPermissions.BinsView, InventoryPermissions.StockView];

    private static readonly string[] OrdersAndTransfers =
    [
        InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCreate, InventoryPermissions.ReservationsDeliver, PickListPermissions.Execute,
        TransferPermissions.View, TransferPermissions.Create, TransferPermissions.Receive, TransferPermissions.Resolve,
    ];

    /// <summary>What a page's own rule (<see cref="PendingSource.Opens"/>) may ask for beside the permissions of its row.</summary>
    private static readonly string[] ScreenPermissions = [InventoryPermissions.BinsView, InventoryPermissions.StockView, InventoryPermissions.ReservationsCancel];

    [Fact]
    public async Task No_source_is_asked_without_its_permission()
    {
        var world = new World();
        var pending = world.Pending();

        await pending.UseAsync(_ => false, Depo);

        Assert.Equal(0, world.Calls);
        Assert.Empty(pending.Rows);
        Assert.Equal(0, pending.Total);
    }

    public static TheoryData<string, string[], string> SourcePermissions => new()
    {
        { "sayim-onay", [InventoryPermissions.CountsView, InventoryPermissions.BinsView, InventoryPermissions.StockView, InventoryPermissions.CountsApprove], "counts" },
        { "sayim-gorevi", [InventoryPermissions.CountsView, InventoryPermissions.BinsView, InventoryPermissions.StockView, InventoryPermissions.CountsPerform], "counts" },
        { "ayirma-suresi-dolan", [InventoryPermissions.ReservationsView], "reservations" },
        { "siparis-teslim-gecikti", [InventoryPermissions.ReservationsView], "reservations" },
        { "siparis-mal-geldi", [InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCreate], "reservations" },
        { "toplanacak", [InventoryPermissions.ReservationsView, PickListPermissions.Execute], "reservations" },
        { "transfer-toplanacak", [TransferPermissions.View, PickListPermissions.Execute], "transfers" },
        { "transfer-arac-bekleyen", [TransferPermissions.View, TransferPermissions.Create], "transfers" },
        { "transfer-gelecek", [TransferPermissions.View, TransferPermissions.Receive], "transfers" },
        { "transfer-fark", [TransferPermissions.View, TransferPermissions.Resolve], "transfers" },
        { "teslim-bekleyen", [InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsDeliver], "reservations" },
        { "sayim-acik", [InventoryPermissions.CountsView, InventoryPermissions.BinsView, InventoryPermissions.StockView], "counts" },
        { "sayim-bayat", [InventoryPermissions.CountsView, InventoryPermissions.BinsView, InventoryPermissions.StockView], "counts" },
        { "cihaz-onay", [IdentityPermissions.DevicesView], "devices" },
        { "is-hatasi", [JobsPermissions.Manage], "jobs" },
        { "tanimsiz-ek", [CatalogPermissions.EquivalenceView], "affixes" },
        { "mal-kabul-kontrol", [InventoryPermissions.ReceivingView, InventoryPermissions.ReceivingPerform], "receipts" },
        { "uyusmazlik-acik", [InventoryPermissions.ReceivingView, InventoryPermissions.ReceivingApprove], "receipts" },
        { "raflanacak", [PutawayPermissions.View, PutawayPermissions.Perform], "putaway" },
    };

    [Theory]
    [MemberData(nameof(SourcePermissions))]
    public async Task Each_source_needs_exactly_its_permissions_and_asks_only_its_endpoint(string key, string[] permissions, string endpoint)
    {
        Assert.Equal(permissions.Order(), PendingWork.Sources.Single(s => s.Key == key).Permissions.Order());

        var world = new World { Reservations = new(1, 1, 1, 1, 1, 1), Counts = new(2, 1, 1, OpenTasks: 1, TasksToCount: 1), PendingDevices = 1, UndefinedAffixes = 1, Jobs = [Job(failing: true)] };
        var pending = world.Pending();
        await pending.UseAsync(permissions.Contains, Depo);

        Assert.Contains(pending.Rows, r => r.Source.Key == key);
        Assert.Equal([endpoint], world.Endpoints.Distinct());
        foreach (var left in permissions)
        {
            var without = world.Pending();
            await without.UseAsync(p => p != left && permissions.Contains(p), Depo);
            Assert.DoesNotContain(without.Rows, r => r.Source.Key == key);
        }
    }

    [Fact]
    public async Task The_orders_that_need_someone_have_their_own_rows_and_open_the_list_filtered()
    {
        var world = new World { Reservations = new(Open: 9, Expired: 1, DeliveryOverdue: 2, ArrivedWaiting: 3) };
        var pending = world.Pending();
        string[] granted = [InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCreate];

        await pending.UseAsync(granted.Contains, Depo);

        Assert.Equal(["reservations"], world.Endpoints);
        Assert.Equal(
            [
                ("Süresi dolan ayırma", 1, "/siparisler?durum=suresi-dolan"),
                ("Teslim tarihi geçen sipariş", 2, "/siparisler?durum=teslim-gecikti"),
                ("Bekleyen ürünü gelen sipariş", 3, "/siparisler?durum=mal-geldi"),
            ],
            pending.Rows.Select(r => (r.Source.Title, r.Count, r.Source.Route)));
        Assert.Equal(6, pending.Total);
    }

    [Fact]
    public async Task What_to_pick_and_what_waits_for_delivery_come_with_the_orders_and_open_their_lists()
    {
        var world = new World { Reservations = new(Open: 9, Expired: 0, ToPick: 4, AwaitingDelivery: 2) };
        var pending = world.Pending();
        string[] granted = [InventoryPermissions.ReservationsView, PickListPermissions.Execute, InventoryPermissions.ReservationsDeliver];

        await pending.UseAsync(granted.Contains, Depo);

        Assert.Equal(["reservations"], world.Endpoints);
        Assert.Equal([("Toplanacak", 4, "/siparisler?durum=toplanacak"), ("Teslim bekleyen", 2, "/gidecekler")],
            pending.Rows.Select(r => (r.Source.Title, r.Count, r.Source.Route)));
    }

    /// <summary>T2-13, R9: the server says how often its documents repeat; every row keeps its number and the badge has each once.</summary>
    [Fact]
    public async Task What_repeats_among_the_rows_of_a_summary_is_taken_off_the_badge_once()
    {
        var world = new World
        {
            Reservations = new(9, 1, 2, 3, 4, 2, Repeated: 5), Transfers = new(4, 3, 2, 1, Repeated: 2), Counts = new(Open: 2, 0, 0),
        };
        var pending = world.Pending();

        await pending.UseAsync(OrdersAndTransfers.Concat(CountReader).Contains, Depo);

        // After the goods that came, one document to put back: who may count and send transfers may open that screen too.
        Assert.Equal([1, 2, 3, 1, 4, 2, 4, 3, 2, 1, 2], pending.Rows.Select(r => r.Count));
        Assert.Equal((12 - 5) + (10 - 2) + 1 + 2, pending.Total);
    }

    /// <summary>A summary that was not read has no rows in the sum, so nothing is taken off for it, not even what the read before said.</summary>
    [Fact]
    public async Task Nothing_is_taken_off_for_a_summary_that_could_not_be_read()
    {
        var world = new World { Reservations = new(9, 0, 2, 0, 2, 0, Repeated: 2), Transfers = new(4, 3, 0, 0, Repeated: 3) };
        var pending = world.Pending();
        await pending.UseAsync(OrdersAndTransfers.Contains, Depo);
        Assert.Equal(2 + 4, pending.Total);

        world.ReservationError = "Sunucuya ulaşılamadı.";
        await pending.RefreshAsync();
        Assert.Equal(4, pending.Total);

        (world.ReservationError, world.ReservationForbidden) = (null, true);
        await pending.RefreshAsync();
        Assert.Equal(4, pending.Total);
    }

    [Theory]
    [InlineData(100, 3 + 4)]
    [InlineData(-5, 5 + 4)]
    public async Task The_rows_of_a_summary_never_count_for_less_than_the_largest_nor_for_more_than_their_sum(int repeated, int total)
    {
        var world = new World { Reservations = new(9, 0, 3, 0, 2, 0, repeated), Transfers = new(4, 0, 0, 0) };
        var pending = world.Pending();

        await pending.UseAsync(OrdersAndTransfers.Contains, Depo);

        Assert.Equal(total, pending.Total);
    }

    /// <summary>
    /// The server counts repeats over the rows it takes the user to see. Its rules are held against the sources here, for every set of
    /// the permissions either side names: a source that changes, comes or goes must change on the server too.
    /// </summary>
    [Fact]
    public async Task The_server_knows_which_rows_of_its_summaries_are_shown()
    {
        var filled = new Dictionary<string, List<PendingSource>>();
        foreach (var source in PendingWork.Sources.Where(s => s.PartOfTotal))
        {
            var world = new World();
            await source.Fetch(world.Reads());
            var endpoint = Assert.Single(world.Endpoints);
            filled[endpoint] = [.. filled.GetValueOrDefault(endpoint) ?? [], source];
        }

        foreach (var (endpoint, rules) in new[] { ("reservations", PendingRows.Orders), ("transfers", PendingRows.Transfers) })
        {
            var sources = filled[endpoint].ToDictionary(s => s.Key);
            Assert.Equal(sources.Keys.Order(), rules.Select(r => r.Key).Order());
            string[] permissions = [.. ScreenPermissions.Union(rules.SelectMany(r => r.Permissions)).Union(sources.Values.SelectMany(s => s.Permissions))];
            for (var set = 0; set < 1 << permissions.Length; set++)
            {
                var held = permissions.Where((_, i) => (set >> i & 1) == 1).ToHashSet();
                foreach (var rule in rules)
                {
                    Assert.True(rule.Permissions.All(held.Contains) == sources[rule.Key].IsFor(held.Contains), $"{rule.Key}: {string.Join(", ", held)}");
                }
            }
        }
    }

    /// <summary>A notification goes to whoever has the row of its work: the rows the server names for that stand here with the same permissions.</summary>
    [Fact]
    public void The_rows_the_notifications_go_by_are_rows_of_the_screen()
    {
        var sources = PendingWork.Sources.ToDictionary(s => s.Key);

        Assert.Equal(
            ["sayim-onay", "siparis-mal-geldi", "teslim-bekleyen", "toplanacak", "transfer-gelecek", "transfer-toplanacak", "uyusmazlik-acik"],
            PendingRows.Notified.Select(r => r.Key).Order());
        Assert.All(PendingRows.Notified, r => Assert.Equal(sources[r.Key].Permissions.Order(), r.Permissions.Order()));
    }

    /// <summary>A count's row leads to Raf Sayımı, so whoever has the row has the screen in the menu, and with nothing less.</summary>
    [Fact]
    public void The_count_rows_are_only_for_who_can_open_the_count_screen()
    {
        var rows = PendingWork.Sources.Where(s => s.Route.StartsWith("/sayim", StringComparison.Ordinal)).ToList();
        string[] held = [.. CountReader, InventoryPermissions.CountsPerform, InventoryPermissions.CountsApprove];

        Assert.Equal(4, rows.Count);
        Assert.All(rows, r => Assert.True(r.IsFor(held.Contains), r.Key));
        Assert.All(held, left =>
        {
            bool Has(string permission) => permission != left && held.Contains(permission);
            Assert.All(rows.Where(r => r.IsFor(Has)), r => Assert.True(ScreenCatalog.CanCount(Has), $"{r.Key} without {left}"));
        });
    }

    [Fact]
    public async Task The_receipt_rows_share_one_summary_for_the_chosen_location()
    {
        var world = new World { Receipts = new(AwaitingControl: 2, OpenDiscrepancies: 3) };
        var pending = world.Pending();
        string[] granted = [InventoryPermissions.ReceivingView, InventoryPermissions.ReceivingPerform, InventoryPermissions.ReceivingApprove];

        await pending.UseAsync(granted.Contains, Depo);

        Assert.Equal(["receipts"], world.Endpoints);
        Assert.Equal([("mal-kabul-kontrol", 2, PendingRoutes.AwaitingReceipts), ("uyusmazlik-acik", 3, PendingRoutes.Discrepancies)],
            pending.Rows.Select(r => (r.Source.Key, r.Count, r.Source.Route)));
        Assert.Equal(5, pending.Total);
    }

    [Fact]
    public async Task Raflanacak_counts_the_products_in_Gelenler_of_the_chosen_location_and_opens_the_putaway_lists()
    {
        var world = new World { WaitingToShelve = 4 };
        var pending = world.Pending();
        string[] granted = [PutawayPermissions.View, PutawayPermissions.Perform];

        await pending.UseAsync(granted.Contains, Depo);

        Assert.Equal([(Guid?)Depo], world.PutawayBranches);
        Assert.Equal([("raflanacak", 4, PendingRoutes.Putaway)], pending.Rows.Select(r => (r.Source.Key, r.Count, r.Source.Route)));
        Assert.Equal("/raflama", PendingRoutes.Putaway);
    }

    /// <summary>T2-09: documents with goods that go back to a shelf, for who may put back an order's or a transfer's.</summary>
    [Fact]
    public async Task What_goes_back_to_a_shelf_is_counted_for_who_may_put_it_back()
    {
        var world = new World { ToPutBack = 3 };
        foreach (var right in new[] { InventoryPermissions.ReservationsCancel, TransferPermissions.Create })
        {
            var pending = world.Pending();
            await pending.UseAsync(new[] { InventoryPermissions.ReservationsView, InventoryPermissions.BinsView, InventoryPermissions.StockView, right }.Contains, Depo);
            Assert.Equal([("Rafa geri alınacak", 3, "/rafa-geri-al")], pending.Rows.Select(r => (r.Source.Title, r.Count, r.Source.Route)));

            var blind = world.Pending();
            await blind.UseAsync(p => p == right, Depo);
            Assert.Empty(blind.Rows);

            // The page needs the shelves too: no counter leads to a page that does not open (review I-4).
            var shelfless = world.Pending();
            await shelfless.UseAsync(new[] { InventoryPermissions.ReservationsView, InventoryPermissions.StockView, right }.Contains, Depo);
            Assert.DoesNotContain(shelfless.Rows, r => r.Source.Key == "rafa-geri-al");
        }

        Assert.Equal([Depo, Depo], world.PutBackBranches);
        await world.Pending().UseAsync(new[] { InventoryPermissions.ReservationsView, InventoryPermissions.BinsView, InventoryPermissions.StockView, InventoryPermissions.ReservationsDeliver }.Contains, Depo);
        Assert.Equal(2, world.PutBackBranches.Count);
        Assert.Equal("raflanacak", PendingWork.Sources[PendingWork.Sources.ToList().FindIndex(s => s.Key == "rafa-geri-al") - 1].Key);
    }

    /// <summary>T2-06, step 12: the four rows share one read and open the list at the same transfers.</summary>
    [Fact]
    public async Task The_transfer_rows_share_one_summary_and_open_the_list_at_their_state()
    {
        var world = new World { Transfers = new(ToPick: 4, AwaitingVehicle: 3, Incoming: 2, Differences: 1) };
        var pending = world.Pending();
        string[] granted = [TransferPermissions.View, PickListPermissions.Execute, TransferPermissions.Create, TransferPermissions.Receive, TransferPermissions.Resolve];

        await pending.UseAsync(granted.Contains, Depo);
        await pending.SetBranchAsync(null);

        Assert.Equal([Depo, null], world.TransferBranches);
        Assert.Equal(
            [
                ("Toplanacak transfer", 4, TransferState.ToPick),
                ("Araç bekleyen transfer", 3, TransferState.AwaitingVehicle),
                ("Gelecek transfer", 2, TransferState.Incoming),
                ("Transfer farkı", 1, TransferState.Difference),
            ],
            pending.Rows.Select(r => (r.Source.Title, r.Count, TransferStates.FromAddress(r.Source.Route.Split("/transferler?durum=")[1])!.Value)));
    }

    [Fact]
    public void Transferler_reads_its_state_from_the_address()
    {
        Assert.All(Enum.GetValues<TransferState>(), s => Assert.Equal(s, TransferStates.FromAddress(TransferStates.AddressName(s))));
        Assert.Null(TransferStates.FromAddress("bilinmeyen"));
        Assert.Null(TransferStates.FromAddress(null));
    }

    [Fact]
    public void Counts_are_written_the_turkish_way()
    {
        Assert.Equal("1.250", PendingTexts.CountText(new PendingCount(1250)));
        Assert.Equal("12", PendingTexts.CountText(new PendingCount(12)));
        Assert.Equal("500+", PendingTexts.CountText(new PendingCount(500, Capped: true)));
    }

    [Fact]
    public async Task Rows_with_nothing_waiting_are_left_out()
    {
        var world = new World { Reservations = new(Open: 4, Expired: 0), Counts = new(0, 0, 0), PendingDevices = 0, UndefinedAffixes = 0 };
        var pending = world.Pending();

        await pending.UseAsync(Everything.Contains, Depo);

        Assert.Empty(pending.Rows);
        Assert.Equal(0, pending.Total);
    }

    [Fact]
    public async Task Each_source_shows_its_count_and_the_badge_counts_each_piece_of_work_once()
    {
        var world = new World { Reservations = new(Open: 4, Expired: 2), Counts = new(Open: 3, PendingApproval: 1, Stale: 1), PendingDevices = 2, UndefinedAffixes = 7 };
        var pending = world.Pending();

        await pending.UseAsync(Everything.Contains, Depo);

        Assert.Equal(
            [("sayim-onay", 1), ("ayirma-suresi-dolan", 2), ("sayim-acik", 2), ("sayim-bayat", 1), ("cihaz-onay", 2), ("tanimsiz-ek", 7)],
            pending.Rows.Select(r => (r.Source.Key, r.Count)));
        Assert.Equal(14, pending.Total);
        Assert.Equal("/siparisler?durum=suresi-dolan", pending.Rows.Single(r => r.Source.Key == "ayirma-suresi-dolan").Source.Route);
        Assert.Equal("/sayim?sekme=onay", pending.Rows.Single(r => r.Source.Key == "sayim-onay").Source.Route);
    }

    [Fact]
    public async Task A_chosen_location_goes_to_the_location_bound_sources_and_all_locations_sends_none()
    {
        var world = new World { Reservations = new(1, 1), Counts = new(1, 0, 0) };
        var pending = world.Pending();

        await pending.UseAsync(Everything.Contains, Depo);
        Assert.Equal([Depo], world.ReservationBranches);
        Assert.Equal([Depo], world.CountBranches);

        await pending.SetBranchAsync(null);
        Assert.Equal([Depo, null], world.ReservationBranches);
        Assert.Equal([Depo, null], world.CountBranches);
        Assert.False(pending.Rows.Single(r => r.Source.Key == "sayim-acik").Source.BranchIndependent);
    }

    [Fact]
    public async Task Devices_and_undefined_affixes_do_not_depend_on_the_location()
    {
        var world = new World { PendingDevices = 1, UndefinedAffixes = 1 };
        var pending = world.Pending();

        await pending.UseAsync(Everything.Contains, Depo);

        Assert.All(pending.Rows.Where(r => r.Source.Key is "cihaz-onay" or "tanimsiz-ek"), r => Assert.True(r.Source.BranchIndependent));
    }

    [Fact]
    public async Task A_failing_source_shows_as_unreadable_without_hiding_the_others_and_is_not_counted()
    {
        var world = new World { Counts = new(2, 0, 0), PendingDevices = 1, ReservationError = "Sunucuya ulaşılamadı." };
        var pending = world.Pending();

        await pending.UseAsync(Everything.Contains, Depo);

        var failed = Assert.Single(pending.Rows, r => r.Source.Key == "ayirma-suresi-dolan");
        Assert.Equal("Sunucuya ulaşılamadı.", failed.Error);
        Assert.Equal(PendingTexts.Unreadable, failed.CountText);
        Assert.Contains(pending.Rows, r => r.Source.Key == "sayim-acik" && r.Count == 2);
        Assert.Equal(3, pending.Total);
    }

    [Fact]
    public async Task A_location_the_user_may_not_read_hides_its_sources_and_says_so()
    {
        var world = new World { Counts = new(2, 0, 0), PendingDevices = 1, ReservationForbidden = true, CountsForbidden = true };
        var pending = world.Pending();

        await pending.UseAsync(Everything.Contains, Depo);

        Assert.Equal(["cihaz-onay"], pending.Rows.Select(r => r.Source.Key));
        Assert.Equal(PendingTexts.Refused, pending.RefusedNote);
        Assert.Equal(1, pending.Total);
    }

    [Fact]
    public async Task A_full_page_of_undefined_affixes_reads_500_plus()
    {
        var world = new World { UndefinedAffixes = PendingWork.UndefinedAffixCap };
        var pending = world.Pending();

        await pending.UseAsync(Everything.Contains, Depo);

        var row = Assert.Single(pending.Rows);
        Assert.Equal("500+", row.CountText);
        Assert.Equal(500, row.Count);
    }

    [Fact]
    public void The_undefined_affix_cap_is_the_lists_cap()
    {
        Assert.Equal(Otomasyon.Modules.Catalog.Equivalence.EquivalenceRules.ListCount, PendingWork.UndefinedAffixCap);
    }

    [Fact]
    public async Task Open_counts_waiting_for_approval_or_over_a_day_are_not_counted_twice()
    {
        // Two counts: one being counted, one waiting for approval; both over a day old (browser check B-6: the badge said 5).
        var world = new World { Counts = new(Open: 2, PendingApproval: 1, Stale: 2) };
        var pending = world.Pending();

        await pending.UseAsync(k => CountReader.Contains(k) || k == InventoryPermissions.CountsApprove, Depo);

        Assert.Equal([("sayim-onay", 1), ("sayim-acik", 1), ("sayim-bayat", 2)], pending.Rows.Select(r => (r.Source.Key, r.Count)));
        Assert.Equal(PendingTexts.AmongOpen, pending.Rows.Single(r => r.Source.Key == "sayim-bayat").Note);
        Assert.Equal(2, pending.Total);
    }

    /// <summary>T2-05, K12: a shelf that is being counted is in "Açık sayım" already, so its task is not a second piece of work.</summary>
    [Fact]
    public async Task A_count_task_is_counted_until_its_count_starts_and_opens_its_tab()
    {
        var world = new World { Counts = new(Open: 1, PendingApproval: 0, Stale: 0, OpenTasks: 3, TasksToCount: 2) };
        var pending = world.Pending();
        string[] granted = [.. CountReader, InventoryPermissions.CountsPerform, InventoryPermissions.CountsApprove];

        await pending.UseAsync(granted.Contains, Depo);

        Assert.Equal([("Sayım görevi", 2, "/sayim?sekme=gorev"), ("Açık sayım", 1, "/sayim")], pending.Rows.Select(r => (r.Source.Title, r.Count, r.Source.Route)));
        Assert.Equal(3, pending.Total);
        Assert.Equal(["sayim-onay", "sayim-gorevi"], PendingWork.Sources.Take(2).Select(s => s.Key));
    }

    [Fact]
    public async Task Counts_waiting_for_approval_need_the_approve_permission()
    {
        var world = new World { Counts = new(Open: 3, PendingApproval: 2, Stale: 0) };
        var pending = world.Pending();

        await pending.UseAsync(CountReader.Contains, Depo);

        Assert.Equal(["sayim-acik"], pending.Rows.Select(r => r.Source.Key));
    }

    [Fact]
    public async Task A_waiting_count_that_locks_its_shelves_stands_out()
    {
        var world = new World { Counts = new(Open: 0, PendingApproval: 2, Stale: 0, LocksEntry: true) };
        var pending = world.Pending();
        await pending.UseAsync(Everything.Contains, Depo);
        var locking = Assert.Single(pending.Rows);

        world.Counts = new(Open: 0, PendingApproval: 2, Stale: 0, LocksEntry: false);
        await pending.RefreshAsync();
        var plain = Assert.Single(pending.Rows);

        Assert.True(locking.Highlight);
        Assert.Equal(PendingTexts.LocksShelves, locking.Note);
        Assert.False(plain.Highlight);
        Assert.Null(plain.Note);
    }

    [Fact]
    public async Task Calls_at_once_share_one_read()
    {
        var gate = new TaskCompletionSource();
        var world = new World { Counts = new(1, 0, 0), Gate = gate };
        var pending = world.Pending();

        var first = pending.UseAsync(CountReader.Contains, Depo);
        var second = pending.RefreshAsync();
        var third = pending.RefreshAsync();
        gate.SetResult();
        await Task.WhenAll(first, second, third);

        Assert.Single(world.CountBranches);
        Assert.Equal(1, Assert.Single(pending.Rows).Count);
    }

    [Fact]
    public async Task When_the_location_changes_quickly_the_last_choice_wins()
    {
        var other = Guid.NewGuid();
        var world = new World { Gate = new TaskCompletionSource() };
        world.CountsFor = branch => branch == Depo ? new(Open: 9, 0, 0) : new(Open: 1, 0, 0);
        var pending = world.Pending();
        var changes = 0;
        pending.Changed += () => changes++;

        var slow = pending.UseAsync(CountReader.Contains, Depo);
        world.Gate = null;
        await pending.SetBranchAsync(other);
        world.ReleaseFirst();
        await slow;

        Assert.Equal(1, Assert.Single(pending.Rows).Count);
        Assert.Equal(other, pending.BranchId);
        Assert.True(changes >= 1);
    }

    [Fact]
    public async Task Reset_forgets_the_user_and_asks_nothing_until_the_next_one_starts()
    {
        var world = new World { Reservations = new(1, 2), Counts = new(1, 1, 1), PendingDevices = 3, UndefinedAffixes = 5 };
        var pending = world.Pending();
        await pending.UseAsync(Everything.Contains, Depo);
        var calls = world.Calls;

        pending.Reset();
        await pending.RefreshAsync();
        await pending.SetBranchAsync(null);
        await pending.RefreshIfOlderAsync(TimeSpan.Zero, DateTimeOffset.UtcNow.AddHours(1));

        Assert.Equal(calls, world.Calls);
        Assert.Empty(pending.Rows);
        Assert.Equal(0, pending.Total);
        Assert.False(pending.Loaded);
        Assert.Null(pending.ReadAt);
        Assert.Null(pending.RefusedNote);
    }

    [Fact]
    public async Task A_read_on_its_way_at_reset_is_dropped()
    {
        var world = new World { Counts = new(Open: 4, PendingApproval: 0, Stale: 0), Gate = new TaskCompletionSource() };
        var pending = world.Pending();
        var first = pending.UseAsync(CountReader.Contains, Depo);

        pending.Reset();
        world.ReleaseFirst();
        await first;

        Assert.Empty(pending.Rows);
        Assert.False(pending.Loaded);
    }

    [Fact]
    public async Task The_next_user_reads_with_their_own_permissions()
    {
        var world = new World { Counts = new(Open: 2, PendingApproval: 0, Stale: 0), PendingDevices = 3 };
        var pending = world.Pending();
        await pending.UseAsync(Everything.Contains, Depo);

        pending.Reset();
        await pending.UseAsync(CountReader.Contains, null);

        Assert.Equal([("sayim-acik", 2)], pending.Rows.Select(r => (r.Source.Key, r.Count)));
        Assert.Equal([Depo, null], world.CountBranches);
    }

    [Fact]
    public async Task Navigation_reads_again_only_when_the_last_read_is_old()
    {
        var world = new World { Counts = new(1, 0, 0) };
        var pending = world.Pending();
        await pending.RefreshIfOlderAsync(TimeSpan.FromMinutes(1), DateTimeOffset.UtcNow.AddHours(1));
        Assert.Equal(0, world.Calls);

        await pending.UseAsync(CountReader.Contains, Depo);
        var read = pending.ReadAt!.Value;
        await pending.RefreshIfOlderAsync(TimeSpan.FromMinutes(1), read.AddSeconds(59));
        Assert.Equal(1, world.Calls);

        await pending.RefreshIfOlderAsync(TimeSpan.FromMinutes(1), read.AddSeconds(61));
        Assert.Equal(2, world.Calls);
    }

    [Fact]
    public async Task A_refused_source_that_does_not_depend_on_the_location_is_left_out_without_the_location_note()
    {
        var world = new World { Counts = new(Open: 1, PendingApproval: 0, Stale: 0), DevicesForbidden = true };
        var pending = world.Pending();

        await pending.UseAsync(k => CountReader.Contains(k) || k == IdentityPermissions.DevicesView, Depo);

        Assert.Equal(["sayim-acik"], pending.Rows.Select(r => r.Source.Key));
        Assert.Null(pending.RefusedNote);
    }

    [Theory]
    [InlineData("suresi-dolan", OrderState.Expired)]
    [InlineData("acik", OrderState.Open)]
    [InlineData("toplanacak", OrderState.ToPick)]
    [InlineData("kapali", OrderState.Closed)]
    [InlineData("tumu", OrderState.All)]
    [InlineData("bilinmeyen", null)]
    [InlineData(null, null)]
    public void Ayrilanlar_reads_its_state_from_the_address(string? text, OrderState? state)
    {
        Assert.Equal(state, OrderStates.FromAddress(text));
        if (state is { } known)
        {
            Assert.Equal(text, OrderStates.AddressName(known));
        }
    }

    /// <summary>T2-14, R9: whoever manages the jobs sees in the badge that one failed; the server says which jobs those are.</summary>
    [Fact]
    public async Task A_failing_enabled_job_is_a_row_in_the_badge_of_who_manages_jobs()
    {
        var world = new World { Jobs = [Job(failing: true), Job(failing: false), Job(failing: true)] };
        var pending = world.Pending();

        await pending.UseAsync(JobsPermissions.Manage.Equals, Depo);

        var row = Assert.Single(pending.Rows);
        Assert.Equal(("Hata alan zamanlanmış iş", 2, "/zamanlanmis-isler"), (row.Source.Title, row.Count, row.Source.Route));
        Assert.True(row.Source.BranchIndependent);
        Assert.Equal(2, pending.Total);

        world.Jobs = [Job(failing: false)];
        await pending.RefreshAsync();
        Assert.Empty(pending.Rows);
    }

    private static JobSummary Job(bool failing) =>
        new("test", "Eski kayıtları sil", "Siler.", null, true, JobFrequency.Daily, null, null, new TimeOnly(3, 0), null, null, [1], null, failing);

    /// <summary>The fake endpoints, counting every call.</summary>
    private sealed class World
    {
        private TaskCompletionSource? held;

        public OrderSummary Reservations { get; set; } = new(0, 0);

        public CountSummary Counts { get; set; } = new(0, 0, 0);

        public Func<Guid?, CountSummary>? CountsFor { get; set; }

        public ReceiptSummary Receipts { get; set; } = new(1, 1);

        public int WaitingToShelve { get; set; } = 1;

        public List<Guid?> PutawayBranches { get; } = [];

        public TransferSummary Transfers { get; set; } = new(1, 1, 1, 1);

        public List<Guid?> TransferBranches { get; } = [];

        public int ToPutBack { get; set; } = 1;

        public List<Guid?> PutBackBranches { get; } = [];

        public IReadOnlyList<JobSummary> Jobs { get; set; } = [];

        public int PendingDevices { get; set; }

        public int UndefinedAffixes { get; set; }

        public string? ReservationError { get; set; }

        public bool ReservationForbidden { get; set; }

        public bool CountsForbidden { get; set; }

        /// <summary>When set, the next count read waits for it (the first of a quick change of location).</summary>
        public TaskCompletionSource? Gate { get; set; }

        public List<Guid?> ReservationBranches { get; } = [];

        public List<Guid?> CountBranches { get; } = [];

        /// <summary>The endpoint of every call, in order: reservations, counts, devices, affixes.</summary>
        public List<string> Endpoints { get; } = [];

        public int Calls { get; private set; }

        public void ReleaseFirst() => held?.SetResult();

        public bool DevicesForbidden { get; set; }

        public PendingReads Reads() =>
            new(Fake.Of<IOrdersClient>(Reservation), Fake.Of<ICountsClient>(Count), Fake.Of<IIdentityAdminClient>(Devices),
                Fake.Of<IEquivalenceClient>(Affixes), Fake.Of<IReceiptsClient>(Receipt), Fake.Of<IPutawayClient>(Putaway),
                Fake.Of<ITransfersClient>(Transfer), Fake.Of<IPutBackClient>(PutBack), Fake.Of<IJobsClient>(JobList), Depo);

        public PendingWork Pending() =>
            new(Fake.Of<IOrdersClient>(Reservation), Fake.Of<ICountsClient>(Count), Fake.Of<IIdentityAdminClient>(Devices),
                Fake.Of<IEquivalenceClient>(Affixes), Fake.Of<IReceiptsClient>(Receipt), Fake.Of<IPutawayClient>(Putaway),
                Fake.Of<ITransfersClient>(Transfer), Fake.Of<IPutBackClient>(PutBack), Fake.Of<IJobsClient>(JobList));

        private async Task<object> PutBack(string method, object?[] args)
        {
            Assert.Equal(nameof(IPutBackClient.GetSummaryAsync), method);
            Endpoints.Add("putback");
            Calls++;
            PutBackBranches.Add((Guid?)args[0]);
            await Task.Yield();
            return ApiResult<PutBackSummary>.Success(new(ToPutBack));
        }

        private async Task<object> Reservation(string method, object?[] args)
        {
            Assert.Equal(nameof(IOrdersClient.GetSummaryAsync), method);
            Endpoints.Add("reservations");
            Calls++;
            ReservationBranches.Add((Guid?)args[0]);
            await Task.Yield();
            return ReservationForbidden ? Forbidden<OrderSummary>()
                : ReservationError is { } error ? ApiResult<OrderSummary>.Failed([error])
                : ApiResult<OrderSummary>.Success(Reservations);
        }

        private async Task<object> Count(string method, object?[] args)
        {
            Assert.Equal(nameof(ICountsClient.GetSummaryAsync), method);
            Endpoints.Add("counts");
            Calls++;
            var branch = (Guid?)args[0];
            CountBranches.Add(branch);
            if (Gate is { } gate)
            {
                held = gate;
                Gate = null;
                await gate.Task;
            }
            else
            {
                await Task.Yield();
            }

            return CountsForbidden ? Forbidden<CountSummary>() : ApiResult<CountSummary>.Success(CountsFor?.Invoke(branch) ?? Counts);
        }

        private async Task<object> JobList(string method, object?[] args)
        {
            Assert.Equal(nameof(IJobsClient.GetJobsAsync), method);
            Endpoints.Add("jobs");
            Calls++;
            await Task.Yield();
            return ApiResult<IReadOnlyList<JobSummary>>.Success(Jobs);
        }

        private async Task<object> Devices(string method, object?[] args)
        {
            Assert.Equal(nameof(IIdentityAdminClient.GetDevicesAsync), method);
            Endpoints.Add("devices");
            Calls++;
            await Task.Yield();
            if (DevicesForbidden)
            {
                return Forbidden<IReadOnlyList<RegisteredDeviceSummary>>();
            }

            IReadOnlyList<RegisteredDeviceSummary> devices =
            [
                .. Enumerable.Range(0, PendingDevices).Select(_ => Device(DeviceStatus.Pending)),
                Device(DeviceStatus.Approved),
                Device(DeviceStatus.Revoked),
            ];
            return ApiResult<IReadOnlyList<RegisteredDeviceSummary>>.Success(devices);
        }

        private async Task<object> Transfer(string method, object?[] args)
        {
            Assert.Equal(nameof(ITransfersClient.GetSummaryAsync), method);
            Endpoints.Add("transfers");
            TransferBranches.Add((Guid?)args[0]);
            Calls++;
            await Task.Yield();
            return ApiResult<TransferSummary>.Success(Transfers);
        }

        private async Task<object> Putaway(string method, object?[] args)
        {
            Assert.Equal(nameof(IPutawayClient.GetSummaryAsync), method);
            Endpoints.Add("putaway");
            PutawayBranches.Add((Guid?)args[0]);
            Calls++;
            await Task.Yield();
            return ApiResult<PutawaySummary>.Success(new(WaitingToShelve));
        }

        private async Task<object> Receipt(string method, object?[] args)
        {
            Assert.Equal(nameof(IReceiptsClient.GetSummaryAsync), method);
            Endpoints.Add("receipts");
            Calls++;
            await Task.Yield();
            return ApiResult<ReceiptSummary>.Success(Receipts);
        }

        private async Task<object> Affixes(string method, object?[] args)
        {
            Assert.Equal(nameof(IEquivalenceClient.GetUndefinedAffixesAsync), method);
            Endpoints.Add("affixes");
            Calls++;
            await Task.Yield();
            IReadOnlyList<UndefinedAffix> rows = [.. Enumerable.Range(0, UndefinedAffixes).Select(_ => (UndefinedAffix)null!)];
            return ApiResult<IReadOnlyList<UndefinedAffix>>.Success(rows);
        }

        private static ApiResult<T> Forbidden<T>() =>
            ApiResult<T>.Failed(new ApiResult { Errors = ["Bu lokasyonu görme yetkiniz yok."], Forbidden = true });

        private static RegisteredDeviceSummary Device(DeviceStatus status) =>
            new(Guid.NewGuid(), null, Channels.None, null, status, true, [], null, null, DateTimeOffset.UtcNow, null, null);
    }
}

/// <summary>
/// A fake of a wide client interface: every call goes to one handler with the method's name and arguments, which answers
/// with the task the method returns. A call the handler does not expect fails the test there.
/// </summary>
public class Fake : DispatchProxy
{
    private Func<string, object?[], Task<object>> handler = null!;

    public static T Of<T>(Func<string, object?[], Task<object>> handler) where T : class
    {
        var proxy = Create<T, Fake>();
        ((Fake)(object)proxy).handler = handler;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var answer = handler(targetMethod!.Name, args ?? []);
        var resultType = targetMethod.ReturnType.GetGenericArguments().Single();
        return typeof(Fake).GetMethod(nameof(Cast), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(resultType).Invoke(null, [answer]);
    }

    private static async Task<T> Cast<T>(Task<object> answer) => (T)await answer;
}
