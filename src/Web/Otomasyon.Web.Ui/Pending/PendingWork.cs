using System.Globalization;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.Web.Ui.Equivalence;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Jobs;
using Otomasyon.Web.Ui.Navigation;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Web.Ui.Pending;

/// <summary>What one source counts: how many, and whether the row stands out with a note.</summary>
public sealed record PendingCount(int Count, bool Highlight = false, string? Note = null, bool Capped = false)
{
    /// <summary>Set by the sources of a summary whose documents may stand in several of its rows.</summary>
    public PendingRepeats? Repeats { get; init; }
}

/// <summary>
/// How often the documents of one summary repeat over the rows this user sees (T2-13, R9), as the server counted it with the
/// summary. The rows that carry the same summary are added up, less this once.
/// </summary>
public sealed record PendingRepeats(string Summary, int Count);

/// <summary>
/// One kind of waiting work of Bekleyen İşler (issue 16b, K5): shown to whoever holds all of
/// <see cref="Permissions"/>, linked to <see cref="Route"/>. <see cref="BranchIndependent"/> sources count every location
/// whatever the top bar shows. <see cref="Fetch"/> reads its count through the refresh's shared reads, so sources of one
/// endpoint cost one call. A source whose work is already counted in another row (<see cref="PartOfTotal"/> false) shows
/// its row but stays out of the badge. T2 adds its documents' sources to <see cref="PendingWork.Sources"/>.
/// </summary>
public sealed record PendingSource(
    string Key, string Title, IReadOnlyList<string> Permissions, string Route, bool BranchIndependent, Func<PendingReads, Task<ApiResult<PendingCount>>> Fetch,
    bool PartOfTotal = true)
{
    /// <summary>The rule of the page the row leads to, when it says more than <see cref="Permissions"/> can; null when those are all.</summary>
    public Func<Func<string, bool>, bool>? Opens { get; init; }

    public bool IsFor(Func<string, bool> has) => Permissions.All(has) && Opens?.Invoke(has) != false;
}

/// <summary>A row of the panel, the bell and Görevler; <see cref="Error"/> is set when its source could not be read.</summary>
public sealed record PendingRow(PendingSource Source, int Count, string CountText, bool Highlight, string? Note, string? Error)
{
    /// <summary>What <see cref="PendingWork.Total"/> takes off the rows of this summary together; null when nothing repeats among them.</summary>
    public PendingRepeats? Repeats { get; init; }
}

/// <summary>The texts of Bekleyen İşler.</summary>
public static class PendingTexts
{
    public const string Title = "Bekleyen İşler";

    public const string Nothing = "Bekleyen iş yok";

    public const string Unreadable = "okunamadı";

    public const string LocksShelves = "rafı kilitli tutar";

    public const string Refused = "Seçili lokasyonda bazı işleri görme yetkiniz yok.";

    public const string AllLocations = "tüm lokasyonlar";

    /// <summary>The note of the 24-hour row: those counts are among the open ones and the ones waiting for approval.</summary>
    public const string AmongOpen = "açık sayımların içinde";

    /// <summary>A count in Turkish (1.250), "500+" for a list that stopped at its cap.</summary>
    public static string CountText(PendingCount count) =>
        count.Count.ToString("N0", CultureInfo.GetCultureInfo("tr-TR")) + (count.Capped ? "+" : string.Empty);
}

/// <summary>
/// The reads one refresh shares between its sources: each endpoint is called at most once, and only when a source the user
/// may see needs it. <see cref="BranchId"/> is the top bar's location; null asks every location the user can see.
/// </summary>
public sealed class PendingReads(IOrdersClient reservations, ICountsClient counts, IIdentityAdminClient identity,
    IEquivalenceClient equivalence, IReceiptsClient receipts, IPutawayClient putaway, ITransfersClient transfers, IPutBackClient putBacks, IJobsClient jobs, Guid? branchId)
{
    private Task<ApiResult<OrderSummary>>? reservationSummary;
    private Task<ApiResult<CountSummary>>? countSummary;
    private Task<ApiResult<IReadOnlyList<RegisteredDeviceSummary>>>? devices;
    private Task<ApiResult<IReadOnlyList<UndefinedAffix>>>? affixes;
    private Task<ApiResult<ReceiptSummary>>? receiptSummary;
    private Task<ApiResult<PutawaySummary>>? putawaySummary;
    private Task<ApiResult<TransferSummary>>? transferSummary;
    private Task<ApiResult<PutBackSummary>>? putBackSummary;
    private Task<ApiResult<IReadOnlyList<JobSummary>>>? jobList;

    public Guid? BranchId => branchId;

    public Task<ApiResult<OrderSummary>> OrderSummary() => reservationSummary ??= reservations.GetSummaryAsync(branchId);

    public Task<ApiResult<CountSummary>> CountSummary() => countSummary ??= counts.GetSummaryAsync(branchId);

    public Task<ApiResult<IReadOnlyList<RegisteredDeviceSummary>>> Devices() => devices ??= identity.GetDevicesAsync();

    public Task<ApiResult<IReadOnlyList<UndefinedAffix>>> UndefinedAffixes() => affixes ??= equivalence.GetUndefinedAffixesAsync();

    public Task<ApiResult<ReceiptSummary>> ReceiptSummary() => receiptSummary ??= receipts.GetSummaryAsync(branchId);

    public Task<ApiResult<PutawaySummary>> PutawaySummary() => putawaySummary ??= putaway.GetSummaryAsync(branchId);

    public Task<ApiResult<TransferSummary>> TransferSummary() => transferSummary ??= transfers.GetSummaryAsync(branchId);

    public Task<ApiResult<PutBackSummary>> PutBackSummary() => putBackSummary ??= putBacks.GetSummaryAsync(branchId);

    public Task<ApiResult<IReadOnlyList<JobSummary>>> Jobs() => jobList ??= jobs.GetJobsAsync();
}

/// <summary>
/// Bekleyen İşler (issue 16b, K5): the one service the home panel, the bell and Görevler read, for the session. It counts
/// only what has an endpoint today; a source the user may not see is never asked; rows with nothing waiting are left out; a
/// source that fails shows as unreadable without hiding the others, and one refused for the chosen location is left out
/// with a note. The counts follow the top bar's location (<see cref="Layout.ShellLocation"/> calls <see cref="SetBranchAsync"/>). Reads started together
/// share one; when the location changes quickly the last choice wins. Issue 17 calls <see cref="RefreshAsync"/> from its
/// live events and listens to <see cref="Changed"/>.
/// </summary>
public sealed class PendingWork
{
    /// <summary>The most rows the undefined-affix list returns (EquivalenceRules.ListCount); a full page reads "500+".</summary>
    public const int UndefinedAffixCap = 500;

    private readonly IOrdersClient reservations;
    private readonly ICountsClient counts;
    private readonly IIdentityAdminClient identity;
    private readonly IEquivalenceClient equivalence;
    private readonly IReceiptsClient receipts;
    private readonly IPutawayClient putaway;
    private readonly ITransfersClient transfers;
    private readonly IPutBackClient putBacks;
    private readonly IJobsClient jobs;
    private readonly LatestRead latest = new();
    private Func<string, bool>? has;
    private Task? running;
    private Guid? runningBranch;

    public PendingWork(
        IOrdersClient reservations, ICountsClient counts, IIdentityAdminClient identity, IEquivalenceClient equivalence, IReceiptsClient receipts,
        IPutawayClient putaway, ITransfersClient transfers, IPutBackClient putBacks, IJobsClient jobs)
    {
        this.jobs = jobs;
        this.putBacks = putBacks;
        this.transfers = transfers;
        this.receipts = receipts;
        this.putaway = putaway;
        this.reservations = reservations;
        this.counts = counts;
        this.identity = identity;
        this.equivalence = equivalence;
    }

    /// <summary>What Raf Sayımı needs, where the rows of the counts lead: <see cref="ScreenCatalog.CanCount"/>, as the server's rows can name it too.</summary>
    private static readonly string[] CountScreen = [InventoryPermissions.CountsView, InventoryPermissions.BinsView, InventoryPermissions.StockView];

    /// <summary>The sources in the order the panel lists them: a count that waits for approval first, it can lock shelves.</summary>
    public static IReadOnlyList<PendingSource> Sources { get; } =
    [
        new("sayim-onay", "Onay bekleyen sayım", [.. CountScreen, InventoryPermissions.CountsApprove], PendingRoutes.CountApproval,
            false, async reads => Map(await reads.CountSummary(), s => new PendingCount(s.PendingApproval, s.LocksEntry && s.PendingApproval > 0,
                s.LocksEntry ? PendingTexts.LocksShelves : null))),
        // A shelf that is being counted is in "Açık sayım" (T2-05, K12).
        new("sayim-gorevi", "Sayım görevi", [.. CountScreen, InventoryPermissions.CountsPerform], PendingRoutes.CountTasks,
            false, async reads => Map(await reads.CountSummary(), s => new PendingCount(s.TasksToCount))),
        new("ayirma-suresi-dolan", "Süresi dolan ayırma", [InventoryPermissions.ReservationsView], PendingRoutes.ExpiredReservations,
            false, async reads => Map(await reads.OrderSummary(), s => Of(s, s.Expired))),
        new("siparis-teslim-gecikti", "Teslim tarihi geçen sipariş", [InventoryPermissions.ReservationsView], PendingRoutes.OverdueOrders,
            false, async reads => Map(await reads.OrderSummary(), s => Of(s, s.DeliveryOverdue))),
        new("siparis-mal-geldi", "Bekleyen ürünü gelen sipariş", [InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCreate],
            PendingRoutes.ArrivedOrders, false, async reads => Map(await reads.OrderSummary(), s => Of(s, s.ArrivedWaiting))),
        new("mal-kabul-kontrol", "Kontrol bekleyen mal kabul", [InventoryPermissions.ReceivingView, InventoryPermissions.ReceivingPerform],
            PendingRoutes.AwaitingReceipts, false, async reads => Map(await reads.ReceiptSummary(), s => new PendingCount(s.AwaitingControl))),
        new("uyusmazlik-acik", "Açık uyuşmazlık", [InventoryPermissions.ReceivingView, InventoryPermissions.ReceivingApprove],
            PendingRoutes.Discrepancies, false, async reads => Map(await reads.ReceiptSummary(), s => new PendingCount(s.OpenDiscrepancies))),
        new("raflanacak", "Raflanacak", [PutawayPermissions.View, PutawayPermissions.Perform],
            PendingRoutes.Putaway, false, async reads => Map(await reads.PutawaySummary(), s => new PendingCount(s.Waiting))),
        new("rafa-geri-al", PutBackTexts.Title, [InventoryPermissions.ReservationsView],
            PendingRoutes.PutBack, false, async reads => Map(await reads.PutBackSummary(), s => new PendingCount(s.Documents)))
        {
            Opens = has => ScreenCatalog.CanPutBack(has),
        },
        new("toplanacak", "Toplanacak", [InventoryPermissions.ReservationsView, PickListPermissions.Execute],
            PendingRoutes.ToPick, false, async reads => Map(await reads.OrderSummary(), s => Of(s, s.ToPick))),
        new("teslim-bekleyen", "Teslim bekleyen", [InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsDeliver],
            PendingRoutes.Outgoing, false, async reads => Map(await reads.OrderSummary(), s => Of(s, s.AwaitingDelivery))),
        new("transfer-toplanacak", "Toplanacak transfer", [TransferPermissions.View, PickListPermissions.Execute],
            PendingRoutes.TransfersToPick, false, async reads => Map(await reads.TransferSummary(), s => Of(s, s.ToPick))),
        new("transfer-arac-bekleyen", "Araç bekleyen transfer", [TransferPermissions.View, TransferPermissions.Create],
            PendingRoutes.TransfersAwaitingVehicle, false, async reads => Map(await reads.TransferSummary(), s => Of(s, s.AwaitingVehicle))),
        new("transfer-gelecek", "Gelecek transfer", [TransferPermissions.View, TransferPermissions.Receive],
            PendingRoutes.TransfersIncoming, false, async reads => Map(await reads.TransferSummary(), s => Of(s, s.Incoming))),
        new("transfer-fark", "Transfer farkı", [TransferPermissions.View, TransferPermissions.Resolve],
            PendingRoutes.TransferDifferences, false, async reads => Map(await reads.TransferSummary(), s => Of(s, s.Differences))),
        new("sayim-acik", "Açık sayım", CountScreen, PendingRoutes.Counts,
            false, async reads => Map(await reads.CountSummary(), s => new PendingCount(Math.Max(0, s.Open - s.PendingApproval)))),
        new("sayim-bayat", "24 saati geçen açık sayım", CountScreen, PendingRoutes.Counts,
            false, async reads => Map(await reads.CountSummary(), s => new PendingCount(s.Stale, Note: PendingTexts.AmongOpen)), PartOfTotal: false),
        new("cihaz-onay", "Onay bekleyen cihaz", [IdentityPermissions.DevicesView], PendingRoutes.Devices,
            true, async reads => Map(await reads.Devices(), list => new PendingCount(list.Count(d => d.Status == DeviceStatus.Pending)))),
        // Whether a job fails is the server's to say: one that is switched off does not (T2-14, R9).
        new("is-hatasi", "Hata alan zamanlanmış iş", [JobsPermissions.Manage], PendingRoutes.Jobs,
            true, async reads => Map(await reads.Jobs(), list => new PendingCount(list.Count(j => j.Failing)))),
        new("tanimsiz-ek", "Tanımsız ek", [CatalogPermissions.EquivalenceView], PendingRoutes.UndefinedAffixes,
            true, async reads => Map(await reads.UndefinedAffixes(), list => new PendingCount(list.Count, Capped: list.Count >= UndefinedAffixCap))),
    ];

    /// <summary>Raised after every read; the panel, the bell and Görevler draw themselves again.</summary>
    public event Action? Changed;

    /// <summary>The rows to show: counts above zero and sources that could not be read.</summary>
    public IReadOnlyList<PendingRow> Rows { get; private set; } = [];

    /// <summary>
    /// The bell's badge: the sum of the rows that were read, each piece of work once. A document in several rows of one summary (a
    /// late order that is to be picked) keeps its place in each and is counted once here; whatever the server takes off, the rows of
    /// a summary count for no less than the largest of them. "Açık sayım" counts the counts still
    /// being counted (the ones waiting for approval have their own row) and the 24-hour row is among those two, so it stays
    /// out (browser check B-6).
    /// </summary>
    public int Total => Rows.Where(r => r.Error is null && r.Source.PartOfTotal).GroupBy(r => r.Repeats).Sum(OfOneSummary);

    private static int OfOneSummary(IGrouping<PendingRepeats?, PendingRow> rows)
    {
        var sum = rows.Sum(r => r.Count);
        return rows.Key is { } repeats ? Math.Max(sum - Math.Max(0, repeats.Count), rows.Max(r => r.Count)) : sum;
    }

    /// <summary>Set when sources were left out because the chosen location refused them.</summary>
    public string? RefusedNote { get; private set; }

    /// <summary>The location the counts are for; null for all locations.</summary>
    public Guid? BranchId { get; private set; }

    /// <summary>Whether a read finished at least once since <see cref="UseAsync"/>.</summary>
    public bool Loaded { get; private set; }

    /// <summary>When the last read finished; the layout reads again on navigation only when it is old.</summary>
    public DateTimeOffset? ReadAt { get; private set; }

    /// <summary>Starts counting for a signed-in user (their permission check on this device's channel) at a location.</summary>
    public Task UseAsync(Func<string, bool> permissions, Guid? branchId)
    {
        has = permissions;
        BranchId = branchId;
        Loaded = false;
        running = null;
        return RefreshAsync();
    }

    /// <summary>The top bar's location changed: counts again for it; a read for the location before is dropped.</summary>
    public Task SetBranchAsync(Guid? branchId)
    {
        BranchId = branchId;
        return RefreshAsync();
    }

    /// <summary>
    /// Forgets the user (sign-out, or another user in the same tab): no rows, no badge, no read on its way, and nothing is
    /// asked again until <see cref="UseAsync"/> starts the next user, so no request goes out with the previous user's
    /// permissions or location (review 16b M2).
    /// </summary>
    public void Reset()
    {
        has = null;
        latest.Start();
        running = null;
        runningBranch = null;
        Rows = [];
        RefusedNote = null;
        BranchId = null;
        Loaded = false;
        ReadAt = null;
        Changed?.Invoke();
    }

    /// <summary>Reads every source again; joins a read already on its way for the same location. Nothing before <see cref="UseAsync"/>.</summary>
    public Task RefreshAsync()
    {
        if (has is not { } permissions)
        {
            return Task.CompletedTask;
        }

        if (running is { IsCompleted: false } && runningBranch == BranchId)
        {
            return running;
        }

        runningBranch = BranchId;
        return running = ReadAsync(latest.Start(), BranchId, permissions);
    }

    /// <summary>
    /// Navigation's read (deviation 8): only when the last read is older than <paramref name="age"/>, so moving between
    /// screens does not ask every source each time. Page open, a location change and Yenile read at once.
    /// </summary>
    public Task RefreshIfOlderAsync(TimeSpan age, DateTimeOffset now) =>
        Loaded && ReadAt is { } read && now - read > age ? RefreshAsync() : Task.CompletedTask;

    /// <summary>The read on its way, if any (tests and the layout wait for it).</summary>
    public Task Idle() => running ?? Task.CompletedTask;

    private async Task ReadAsync(int turn, Guid? branchId, Func<string, bool> permissions)
    {
        var reads = new PendingReads(reservations, counts, identity, equivalence, receipts, putaway, transfers, putBacks, jobs, branchId);
        var visible = Sources.Where(source => source.IsFor(permissions)).ToList();
        var answers = await Task.WhenAll(visible.Select(source => FetchAsync(source, reads)));
        if (!latest.IsLatest(turn))
        {
            return;
        }

        var rows = new List<PendingRow>();
        var refused = false;
        foreach (var (source, answer) in visible.Zip(answers))
        {
            if (answer.Forbidden && source.BranchIndependent)
            {
                // Not about the location (the user's permissions changed since sign-in): left out without the location note.
            }
            else if (answer.Forbidden)
            {
                refused = true;
            }
            else if (!answer.Succeeded)
            {
                rows.Add(new PendingRow(source, 0, PendingTexts.Unreadable, false, null, answer.ErrorText));
            }
            else if (answer.Value is { Count: > 0 } count)
            {
                rows.Add(new PendingRow(source, count.Count, PendingTexts.CountText(count), count.Highlight, count.Note, null) { Repeats = count.Repeats });
            }
        }

        Rows = rows;
        RefusedNote = refused ? PendingTexts.Refused : null;
        Loaded = true;
        ReadAt = DateTimeOffset.UtcNow;
        Changed?.Invoke();
    }

    private static PendingCount Of(OrderSummary summary, int count) => new(count) { Repeats = new("orders", summary.Repeated) };

    private static PendingCount Of(TransferSummary summary, int count) => new(count) { Repeats = new("transfers", summary.Repeated) };

    private static async Task<ApiResult<PendingCount>> FetchAsync(PendingSource source, PendingReads reads)
    {
        try
        {
            return await source.Fetch(reads);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A source must not take the others down; it shows as unreadable.
            return ApiResult<PendingCount>.Failed([PendingTexts.Unreadable]);
        }
    }

    private static ApiResult<PendingCount> Map<T>(ApiResult<T> result, Func<T, PendingCount> count) =>
        result.Succeeded ? ApiResult<PendingCount>.Success(count(result.Value!)) : ApiResult<PendingCount>.Failed(result);
}

/// <summary>The addresses Bekleyen İşler links to: the screens open at the tab or state of the row.</summary>
public static class PendingRoutes
{
    public const string ExpiredReservations = "/siparisler?durum=suresi-dolan";

    public const string OverdueOrders = "/siparisler?durum=teslim-gecikti";

    public const string ArrivedOrders = "/siparisler?durum=mal-geldi";

    public const string ToPick = "/siparisler?durum=toplanacak";

    public const string Outgoing = "/gidecekler";

    public const string TransfersToPick = "/transferler?durum=toplanacak";

    public const string TransfersAwaitingVehicle = "/transferler?durum=arac-bekleyen";

    public const string TransfersIncoming = "/transferler?durum=gelecek";

    public const string TransferDifferences = "/transferler?durum=fark";

    public const string CountApproval = "/sayim?sekme=onay";

    public const string CountTasks = "/sayim?sekme=gorev";

    public const string Counts = "/sayim";

    public const string AwaitingReceipts = "/mal-kabul?durum=kontrol-bekleyen";

    public const string Discrepancies = "/uyusmazliklar";

    public const string Putaway = "/raflama";

    public const string PutBack = "/rafa-geri-al";

    public const string Devices = "/cihazlar";

    public const string Jobs = "/zamanlanmis-isler";

    public const string UndefinedAffixes = "/tanimsiz-ekler";

    /// <summary>Görevler: Bekleyen İşler on a page of its own (the phone's bottom bar).</summary>
    public const string Tasks = "/gorevler";
}
