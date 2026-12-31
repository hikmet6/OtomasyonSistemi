using MudBlazor;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.Web.Ui.Notifications;

/// <summary>
/// The notifications of the signed-in person (T2-13) as the bell and Bildirimler share them: how many are unread, the latest few, and
/// marking them. Started and forgotten with the user by <see cref="Layout.ShellLocation"/>, read again by live signals and on
/// navigation like Bekleyen İşler. Only the answer to the latest reading is used, and nothing of one person outlives
/// <see cref="Reset"/>.
/// </summary>
public sealed class NotificationFeed(INotificationsClient client)
{
    /// <summary>How many the bell's panel shows.</summary>
    public const int PanelRows = 5;

    /// <summary>What changes the notifications: a new one or one read elsewhere, and the work whose end makes one done.</summary>
    public static IReadOnlyList<LiveTopic> Topics { get; } =
        [LiveTopic.Notifications, LiveTopic.Reservations, LiveTopic.Transfers, LiveTopic.Receiving, LiveTopic.Counts, LiveTopic.Stock];

    private readonly LatestRead latest = new();

    // What this browser marked, for as long as answers asked for before that may still come (Seen).
    private readonly HashSet<long> read = [];
    private readonly HashSet<long> marking = [];

    // Every notification an answer had: "Tümünü okundu say" marks these and none that the person sees only later.
    private readonly HashSet<long> seen = [];
    private long readUpTo;
    private int readUpToAt;

    // Moves on whenever the person is forgotten: an answer to the one before changes nothing.
    private int person;
    private bool used;
    private Task running = Task.CompletedTask;

    /// <summary>Raised after every reading and marking; the bell and the page draw themselves again.</summary>
    public event Action? Changed;

    /// <summary>How many are unread and still wait for somebody; null while nobody knows (not read yet, or it failed).</summary>
    public int? Unread { get; private set; }

    /// <summary>The newest <see cref="PanelRows"/>; empty as well when they could not be read (<see cref="Error"/>).</summary>
    public IReadOnlyList<NotificationItem> Latest { get; private set; } = [];

    /// <summary>Whether a reading finished at least once since <see cref="UseAsync"/>.</summary>
    public bool Loaded { get; private set; }

    /// <summary>Why the last reading failed.</summary>
    public string? Error { get; private set; }

    /// <summary>When the last reading that worked finished; the layout reads again on navigation only when it is old.</summary>
    public DateTimeOffset? ReadAt { get; private set; }

    /// <summary>How many markings of this browser succeeded: whoever asks for a list keeps it for <see cref="Seen"/>.</summary>
    public int Marks { get; private set; }

    /// <summary>Starts for a person who signed in.</summary>
    public Task UseAsync()
    {
        used = true;
        return RefreshAsync();
    }

    /// <summary>Forgets the person (sign-out, or another user in the same tab); nothing is asked again until <see cref="UseAsync"/>.</summary>
    public void Reset()
    {
        used = false;
        person++;
        latest.Start();
        running = Task.CompletedTask;
        read.Clear();
        marking.Clear();
        seen.Clear();
        (readUpTo, readUpToAt) = (0, 0);
        (Unread, Latest, Loaded, Error, ReadAt) = (null, [], false, null, null);
        Changed?.Invoke();
    }

    /// <summary>
    /// Reads the number and the latest again. It does not join a reading on its way: that one may have been answered before what the
    /// caller wants to see happened.
    /// </summary>
    public Task RefreshAsync() => used ? running = ReadAsync(latest.Start()) : Task.CompletedTask;

    /// <summary>Navigation's reading: when the last one failed, unless one is on its way, or is older than <paramref name="age"/>.</summary>
    public Task RefreshIfOlderAsync(TimeSpan age, DateTimeOffset now) =>
        (Error is not null && running.IsCompleted) || (Error is null && ReadAt is { } at && now - at > age) ? RefreshAsync() : Task.CompletedTask;

    /// <summary>The latest reading on its way, if any (tests wait for it).</summary>
    public Task Idle() => running;

    /// <summary>Whether a notification calls for the person: not read, here or elsewhere, and its work still waits.</summary>
    public bool IsUnread(NotificationItem item) => item.DoneText is null && !IsRead(item);

    /// <summary>
    /// Takes note of a list the server answered, asked for when <see cref="Marks"/> was <paramref name="asked"/>. Asked for after the
    /// last marking it knows better than this browser; asked for before it, what was marked meanwhile stays read.
    /// </summary>
    public void Seen(IEnumerable<NotificationItem> items, int asked)
    {
        foreach (var item in items)
        {
            seen.Add(item.Id);
            if (asked < readUpToAt && item.Id <= readUpTo)
            {
                read.Add(item.Id);
            }
            else if (asked == Marks && !item.Read)
            {
                read.Remove(item.Id);
            }
        }
    }

    /// <summary>
    /// Marks one the person opens. It never throws and the way to the document does not wait for it: a notification that could not be
    /// marked stays unread.
    /// </summary>
    public async Task MarkReadAsync(NotificationItem item)
    {
        if (IsRead(item) || !marking.Add(item.Id))
        {
            return;
        }

        var mine = person;
        var answer = await AskAsync(() => client.ReadAsync(item.Id));
        if (mine != person)
        {
            return;
        }

        marking.Remove(item.Id);
        if (answer.Succeeded)
        {
            read.Add(item.Id);
            Marks++;
            Changed?.Invoke();
        }

        // After a refusal too: the notification may be gone (a right that was taken away).
        await RefreshAsync();
    }

    /// <summary>"Tümünü okundu say": everything up to the newest one the person has before them, so one that comes meanwhile stays unread.</summary>
    public async Task<ApiResult> MarkAllAsync(long upTo)
    {
        var mine = person;
        var answer = await AskAsync(() => client.ReadAllAsync(upTo));
        if (mine != person || !answer.Succeeded)
        {
            return answer;
        }

        read.UnionWith(seen.Where(id => id <= upTo));
        (readUpTo, readUpToAt) = (Math.Max(readUpTo, upTo), ++Marks);
        Changed?.Invoke();
        await RefreshAsync();
        return answer;
    }

    private bool IsRead(NotificationItem item) => item.Read || read.Contains(item.Id);

    private async Task ReadAsync(int turn)
    {
        var asked = Marks;
        var summaryCall = AskAsync(async () => await client.GetSummaryAsync());
        var listCall = AskAsync(async () => await client.ListAsync(null, PanelRows));
        var (summary, list) = (await summaryCall, await listCall);
        if (!latest.IsLatest(turn))
        {
            return;
        }

        // Half an answer would show a number without its rows, or rows that nobody can say the number of.
        var failure = !summary.Succeeded ? summary : !list.Succeeded ? list : null;
        Unread = failure is null ? ((ApiResult<NotificationSummary>)summary).Value!.Unread : null;
        Latest = failure is null ? ((ApiResult<NotificationPage>)list).Value!.Items : [];
        (Loaded, Error, ReadAt) = (true, failure?.ErrorText, failure is null ? DateTimeOffset.UtcNow : ReadAt);
        Seen(Latest, asked);
        Changed?.Invoke();
    }

    private static async Task<ApiResult> AskAsync(Func<Task<ApiResult>> ask)
    {
        try
        {
            return await ask();
        }
        catch (Exception)
        {
            return ApiResult.Failed([NotificationTexts.NoAnswer]);
        }
    }
}

/// <summary>The words, the addresses and the pictures of Bildirimler.</summary>
public static class NotificationTexts
{
    public const string Title = "Bildirimler";

    public const string Path = "/bildirimler";

    public const string Unreadable = "Bildirimler okunamadı";

    public const string Nothing = "Bildirim yok";

    public const string Loading = "Okunuyor…";

    public const string ReadAll = "Tümünü okundu say";

    public const string ReadAllFailed = "Okundu sayılamadı";

    public const string UnreadMark = "Okunmadı";

    public const string NoAnswer = "Beklenmeyen bir sorun oldu; tekrar deneyin.";

    /// <summary>The bell in words: the waiting work of its number, then the unread notifications of its dot.</summary>
    public static string Bell(string work, NotificationFeed feed) => feed switch
    {
        { Error: not null } => $"{work}; bildirimler okunamadı",
        { Unread: > 0 and var count } => $"{work}; okunmamış bildirim: {count}",
        _ => work,
    };

    public static string Icon(NotificationKind kind) => kind switch
    {
        NotificationKind.UrgentOrder => Icons.Material.Filled.PriorityHigh,
        NotificationKind.IncomingTransfer => Icons.Material.Filled.LocalShipping,
        NotificationKind.ReceiptDiscrepancy => Icons.Material.Filled.ReportProblem,
        NotificationKind.CountApproval => Icons.Material.Filled.Checklist,
        NotificationKind.ArrivedGoods => Icons.Material.Filled.Inventory,
        _ => Icons.Material.Filled.Notifications,
    };
}
