namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>
/// Why a pick list (Toplama listesi, T2-04) closed; an open list has none. The numbers are stored; never renumber them.
/// </summary>
public enum PickCloseKind
{
    /// <summary>Every line was picked. A reversal of a picking opens it again.</summary>
    Completed = 1,

    /// <summary>"Listeyi kapat" with a reason; what was picked stays in Gidecekler.</summary>
    Manual = 2,

    /// <summary>The source document closed or was cancelled, or takes none of the goods left on the list.</summary>
    SourceDone = 3,
}
