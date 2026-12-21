namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>
/// Why a putaway list (Raflama listesi, T2-02) closed; an open list has none. The numbers are stored; never renumber them.
/// </summary>
public enum PutawayCloseKind
{
    /// <summary>Every line was shelved. A reversal of a shelving opens it again.</summary>
    Completed = 1,

    /// <summary>"Listeyi kapat" with a reason; what was left stays in Gelenler.</summary>
    ByUser = 2,

    /// <summary>The lines left have no goods in Gelenler any more (sold, reserved or moved another way).</summary>
    NothingLeft = 3,
}

/// <summary>
/// Whether the goods a document (a goods receipt) brought into Gelenler are on the shelves (Raflandı, T2-02 K7). Derived
/// from the ledger and the balances, never stored.
/// </summary>
public enum ShelvingState
{
    /// <summary>No goods of the document's batches ever came into Gelenler.</summary>
    NothingToShelve = 0,

    /// <summary>Goods of the document's batches are in Gelenler.</summary>
    Waiting = 1,

    /// <summary>They came into Gelenler and none are left there.</summary>
    Shelved = 2,
}
