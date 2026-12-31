using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>
/// A stored notification (Bildirim, T2-13): one event of one document at one location. It keeps neither a text nor who gets it:
/// both, and whether the work is done, are read from the document and the reader's rights when it is shown. Written in the
/// transaction of its event by <c>NotificationWriter</c>, never changed afterwards.
/// </summary>
internal sealed class Notification
{
    /// <summary>Given by the database; the newest has the highest.</summary>
    public long Id { get; set; }

    public NotificationKind Kind { get; set; }

    /// <summary>The location whose people are told.</summary>
    public Guid BranchId { get; set; }

    /// <summary>An order is always named as <see cref="Contracts.DocumentKind.CustomerOrder"/>, whatever kind its movements carry.</summary>
    public DocumentKind DocumentKind { get; set; }

    public Guid DocumentId { get; set; }

    /// <summary>1, 2, …: the same kind for the same document and location again; the highest is the one that counts.</summary>
    public int Sequence { get; set; }

    /// <summary>The movement that caused it, where the kind needs one: a vehicle's departure, the arrival of goods fetched for an order.</summary>
    public Guid? MovementId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Who caused it; null when no user did.</summary>
    public Guid? CreatedBy { get; set; }
}

/// <summary>That a person read a notification, on whatever device. Never taken back; it goes with its notification.</summary>
internal sealed class NotificationRead
{
    public long NotificationId { get; set; }

    public Guid UserId { get; set; }

    public DateTimeOffset ReadAt { get; set; }
}
