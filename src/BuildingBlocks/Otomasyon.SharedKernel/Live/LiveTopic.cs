namespace Otomasyon.SharedKernel.Live;

/// <summary>
/// What a live signal is about (issue 17, K2). The numbers go over the wire and are never renumbered: a new topic takes
/// a new number (T2's documents), an old one keeps its own. A client ignores a topic it does not know.
/// </summary>
public enum LiveTopic
{
    /// <summary>Balances changed: a stock movement was posted (or reversed).</summary>
    Stock = 1,

    /// <summary>A reservation was opened, added to, delivered, cancelled or extended.</summary>
    Reservations = 2,

    /// <summary>A count was started, counted, finished, approved, sent back or cancelled.</summary>
    Counts = 3,

    /// <summary>A device waits for approval, or was approved or revoked.</summary>
    Devices = 4,

    /// <summary>Cards, definitions, reference data or an import of them changed.</summary>
    Catalog = 5,

    /// <summary>Server only: who may see what changed (users, roles, permissions, devices, locations). Never sent to a client.</summary>
    Access = 6,

    /// <summary>A goods receipt was opened, changed, counted, controlled, decided on or cancelled (T2-01).</summary>
    Receiving = 7,

    /// <summary>A putaway list was opened, shelved from or closed, or a shelving undone (T2-02); a shelving and its undoing send Stock as well.</summary>
    Putaway = 8,

    /// <summary>
    /// A pick list was opened, picked from or closed, or its order cancelled or a movement of it undone (T2-04). The document
    /// is the list; it is the order when the change came from the order.
    /// </summary>
    Picking = 9,

    /// <summary>A transfer was opened, picked for, cancelled or its goods moved (T2-06): the document is the transfer, the locations are both of its ends.</summary>
    Transfers = 10,

    /// <summary>A notification was written for somebody at the locations (T2-13); it names no document, the reader asks for what is theirs.</summary>
    Notifications = 11,

    /// <summary>A scheduled job was saved, or a run of it started or ended (T2-14); it names nothing and belongs to no location.</summary>
    Jobs = 12,

    /// <summary>A quote was written (CRM): the document is the quote, none for a new one; no location.</summary>
    Quotes = 13,

    /// <summary>A contact person or an activity of a company was written (CRM): the document is the party, no location.</summary>
    PartyCrm = 14,
}

/// <summary>How hurried a signal is: a bulk write (the opening import) is sent at most every ten seconds.</summary>
public enum LivePace
{
    Normal = 0,
    Bulk = 1,
}
