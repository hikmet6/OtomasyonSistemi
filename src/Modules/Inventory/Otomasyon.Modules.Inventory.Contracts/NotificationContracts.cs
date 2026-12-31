namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>
/// What a stored notification (Bildirim, T2-13) tells. Stored and sent as a number: a new kind takes a new number, an old one
/// keeps its own.
/// </summary>
public enum NotificationKind
{
    /// <summary>An order became urgent, or an urgent order asks another location for goods; the document is the order or that transfer.</summary>
    UrgentOrder = 1,

    /// <summary>A vehicle of a transfer left for the location, one notification per vehicle.</summary>
    IncomingTransfer = 2,

    /// <summary>A receipt's control ended with a difference somebody has to decide on.</summary>
    ReceiptDiscrepancy = 3,

    /// <summary>A count ended with a difference and waits for an approver.</summary>
    CountApproval = 4,

    /// <summary>Goods an order waits for are there.</summary>
    ArrivedGoods = 5,
}

/// <summary>
/// A notification as its reader sees it now. <paramref name="Text"/> names the document and carries neither a price nor a quantity;
/// <paramref name="DoneText"/> is the word for work that waits for nobody any more (Tamamlandı, İptal edildi, Acil değil), null while it
/// waits. <paramref name="Read"/> is the reader's own, on every device.
/// </summary>
public sealed record NotificationItem(
    long Id, NotificationKind Kind, string Text, string? DoneText, DateTimeOffset CreatedAt, bool Read, DocumentKind DocumentKind, Guid DocumentId);

/// <summary>A page of notifications, the newest first; the next page starts before <paramref name="Next"/>, null when nothing follows.</summary>
public sealed record NotificationPage(IReadOnlyList<NotificationItem> Items, long? Next);

/// <summary>
/// How many of the reader's notifications are unread and still wait for somebody, and the newest they can see (0: none), up to which
/// "Tümünü okundu say" reads.
/// </summary>
public sealed record NotificationSummary(int Unread, long Newest);

/// <summary>"Tümünü okundu say": reads what the person had before them, not what came since.</summary>
public sealed record ReadAllNotificationsRequest(long UpTo);
