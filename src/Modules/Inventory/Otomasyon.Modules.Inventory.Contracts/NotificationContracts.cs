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
