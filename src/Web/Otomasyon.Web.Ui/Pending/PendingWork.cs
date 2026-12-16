using System.Globalization;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Equivalence;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Web.Ui.Pending;

/// <summary>What one source counts: how many, and whether the row stands out with a note.</summary>
public sealed record PendingCount(int Count, bool Highlight = false, string? Note = null, bool Capped = false);

/// <summary>
/// One kind of waiting work of Bekleyen İşler (issue 16b, K5): shown to whoever holds all of
/// <see cref="Permissions"/>, linked to <see cref="Route"/>. <see cref="BranchIndependent"/> sources count every location
/// whatever the top bar shows. <see cref="Fetch"/> reads its count through the refresh's shared reads, so sources of one
/// endpoint cost one call. T2 adds its documents' sources to <see cref="PendingWork.Sources"/>.
/// </summary>
public sealed record PendingSource(
    string Key, string Title, IReadOnlyList<string> Permissions, string Route, bool BranchIndependent, Func<PendingReads, Task<ApiResult<PendingCount>>> Fetch);

/// <summary>A row of the panel, the bell and Görevler; <see cref="Error"/> is set when its source could not be read.</summary>
public sealed record PendingRow(PendingSource Source, int Count, string CountText, bool Highlight, string? Note, string? Error);

/// <summary>The texts of Bekleyen İşler.</summary>
public static class PendingTexts
{
    public const string Title = "Bekleyen İşler";

    public const string Nothing = "Bekleyen iş yok";

    public const string Unreadable = "okunamadı";

    public const string LocksShelves = "rafı kilitli tutar";

    public const string Refused = "Seçili lokasyonda bazı işleri görme yetkiniz yok.";

    public const string AllLocations = "tüm lokasyonlar";

    /// <summary>A count in Turkish (1.250), "500+" for a list that stopped at its cap.</summary>
    public static string CountText(PendingCount count) =>
        count.Count.ToString("N0", CultureInfo.GetCultureInfo("tr-TR")) + (count.Capped ? "+" : string.Empty);
}

/// <summary>
/// The reads one refresh shares between its sources: each endpoint is called at most once, and only when a source the user
/// may see needs it. <see cref="BranchId"/> is the top bar's location; null asks every location the user can see.
/// </summary>
public sealed class PendingReads(IReservationsClient reservations, ICountsClient counts, IIdentityAdminClient identity,
    IEquivalenceClient equivalence, Guid? branchId)
{
    private Task<ApiResult<ReservationSummary>>? reservationSummary;
    private Task<ApiResult<CountSummary>>? countSummary;
    private Task<ApiResult<IReadOnlyList<RegisteredDeviceSummary>>>? devices;
    private Task<ApiResult<IReadOnlyList<UndefinedAffix>>>? affixes;

    public Guid? BranchId => branchId;

    public Task<ApiResult<ReservationSummary>> ReservationSummary() => reservationSummary ??= reservations.GetSummaryAsync(branchId);

    public Task<ApiResult<CountSummary>> CountSummary() => countSummary ??= counts.GetSummaryAsync(branchId);

    public Task<ApiResult<IReadOnlyList<RegisteredDeviceSummary>>> Devices() => devices ??= identity.GetDevicesAsync();

    public Task<ApiResult<IReadOnlyList<UndefinedAffix>>> UndefinedAffixes() => affixes ??= equivalence.GetUndefinedAffixesAsync();
}

/// <summary>
/// Bekleyen İşler (issue 16b, K5): the one service the home panel, the bell and Görevler read, for the session. It counts
/// only what has an endpoint today; a source the user may not see is never asked; rows with nothing waiting are left out; a
/// source that fails shows as unreadable without hiding the others, and one refused for the chosen location is left out
/// with a note. The counts follow the top bar's location (<see cref="LocationPreference.Changed"/>). Reads started together
/// share one; when the location changes quickly the last choice wins. Issue 17 calls <see cref="RefreshAsync"/> from its
/// live events and listens to <see cref="Changed"/>.
/// </summary>
public sealed class PendingWork
{
    /// <summary>The most rows the undefined-affix list returns (EquivalenceRules.ListCount); a full page reads "500+".</summary>
    public const int UndefinedAffixCap = 500;

    private readonly IReservationsClient reservations;
    private readonly ICountsClient counts;
    private readonly IIdentityAdminClient identity;
    private readonly IEquivalenceClient equivalence;
    private readonly LatestRead latest = new();
    private Func<string, bool> has = _ => false;
    private Task? running;
    private Guid? runningBranch;

    public PendingWork(IReservationsClient reservations, ICountsClient counts, IIdentityAdminClient identity, IEquivalenceClient equivalence,
        LocationPreference location)
    {
        this.reservations = reservations;
        this.counts = counts;
        this.identity = identity;
        this.equivalence = equivalence;
        location.Changed += branch => _ = SetBranchAsync(branch);
    }

    /// <summary>The sources in the order the panel lists them: a count that waits for approval first, it can lock shelves.</summary>
    public static IReadOnlyList<PendingSource> Sources { get; } =
    [
        new("sayim-onay", "Onay bekleyen sayım", [InventoryPermissions.CountsView, InventoryPermissions.CountsApprove], PendingRoutes.CountApproval,
            false, async reads => Map(await reads.CountSummary(), s => new PendingCount(s.PendingApproval, s.LocksEntry && s.PendingApproval > 0,
                s.LocksEntry ? PendingTexts.LocksShelves : null))),
        new("ayirma-suresi-dolan", "Süresi dolan ayırma", [InventoryPermissions.ReservationsView], PendingRoutes.ExpiredReservations,
            false, async reads => Map(await reads.ReservationSummary(), s => new PendingCount(s.Expired))),
        new("sayim-acik", "Açık sayım", [InventoryPermissions.CountsView], PendingRoutes.Counts,
            false, async reads => Map(await reads.CountSummary(), s => new PendingCount(s.Open))),
        new("sayim-bayat", "24 saati geçen açık sayım", [InventoryPermissions.CountsView], PendingRoutes.Counts,
            false, async reads => Map(await reads.CountSummary(), s => new PendingCount(s.Stale))),
        new("cihaz-onay", "Onay bekleyen cihaz", [IdentityPermissions.DevicesView], PendingRoutes.Devices,
            true, async reads => Map(await reads.Devices(), list => new PendingCount(list.Count(d => d.Status == DeviceStatus.Pending)))),
        new("tanimsiz-ek", "Tanımsız ek", [CatalogPermissions.EquivalenceView], PendingRoutes.UndefinedAffixes,
            true, async reads => Map(await reads.UndefinedAffixes(), list => new PendingCount(list.Count, Capped: list.Count >= UndefinedAffixCap))),
    ];

    /// <summary>Raised after every read; the panel, the bell and Görevler draw themselves again.</summary>
    public event Action? Changed;

    /// <summary>The rows to show: counts above zero and sources that could not be read.</summary>
    public IReadOnlyList<PendingRow> Rows { get; private set; } = [];

    /// <summary>The bell's badge: the sum of the rows that were read.</summary>
    public int Total => Rows.Where(r => r.Error is null).Sum(r => r.Count);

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

    /// <summary>Reads every source again; joins a read already on its way for the same location.</summary>
    public Task RefreshAsync()
    {
        if (running is { IsCompleted: false } && runningBranch == BranchId)
        {
            return running;
        }

        runningBranch = BranchId;
        return running = ReadAsync(latest.Start(), BranchId, has);
    }

    /// <summary>The read on its way, if any (tests and the layout wait for it).</summary>
    public Task Idle() => running ?? Task.CompletedTask;

    private async Task ReadAsync(int turn, Guid? branchId, Func<string, bool> permissions)
    {
        var reads = new PendingReads(reservations, counts, identity, equivalence, branchId);
        var visible = Sources.Where(source => source.Permissions.All(permissions)).ToList();
        var answers = await Task.WhenAll(visible.Select(source => FetchAsync(source, reads)));
        if (!latest.IsLatest(turn))
        {
            return;
        }

        var rows = new List<PendingRow>();
        var refused = false;
        foreach (var (source, answer) in visible.Zip(answers))
        {
            if (answer.Forbidden)
            {
                refused = true;
            }
            else if (!answer.Succeeded)
            {
                rows.Add(new PendingRow(source, 0, PendingTexts.Unreadable, false, null, answer.ErrorText));
            }
            else if (answer.Value is { Count: > 0 } count)
            {
                rows.Add(new PendingRow(source, count.Count, PendingTexts.CountText(count), count.Highlight, count.Note, null));
            }
        }

        Rows = rows;
        RefusedNote = refused ? PendingTexts.Refused : null;
        Loaded = true;
        ReadAt = DateTimeOffset.UtcNow;
        Changed?.Invoke();
    }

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
    public const string ExpiredReservations = "/ayrilanlar?durum=suresi-dolan";

    public const string CountApproval = "/sayim?sekme=onay";

    public const string Counts = "/sayim";

    public const string Devices = "/cihazlar";

    public const string UndefinedAffixes = "/tanimsiz-ekler";

    /// <summary>Görevler: Bekleyen İşler on a page of its own (the phone's bottom bar).</summary>
    public const string Tasks = "/gorevler";
}
