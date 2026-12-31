using System.Globalization;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;

namespace Otomasyon.Modules.Inventory.Putaway;

/// <summary>A product's balance on a bin of the location, as the suggestion reads it (one row per storage condition).</summary>
internal sealed record ShelfHolding(
    Guid BinId, string Code, string SortKey, BinKind Kind, bool IsActive, bool CountLocked, Guid ConditionId, decimal Quantity);

/// <summary>A shelf to suggest: the product's whole quantity on it, and whether it holds the line's condition.</summary>
internal sealed record ShelfOption(Guid BinId, string Code, string SortKey, decimal Quantity, bool SameCondition);

/// <summary>What a line of a list stands at: planned, shelved (from the ledger) and what Gelenler holds in its scope.</summary>
internal readonly record struct PutawayLineState(decimal Planned, decimal Shelved, decimal InScope);

/// <summary>A batch's balance in Gelenler, to split a shelving of a list with a source document.</summary>
internal readonly record struct BatchBalance(Guid BatchId, DateOnly ReceiptDate, decimal Quantity);

/// <summary>
/// The putaway list rules that need no database (T2-02). A list is a thin document over Gelenler: it never writes or
/// holds stock; what was shelved is read from the ledger, what is left is bounded by what Gelenler still holds.
/// </summary>
internal static class PutawayRules
{
    public const int CodeLength = 20;

    public const int NoteLength = 500;

    public const int ReasonLength = 500;

    public const int MaxLines = 500;

    /// <summary>How many current shelves a line's detail offers besides the stored suggestion.</summary>
    public const int MaxAlternatives = 3;

    public const string KeyRequiredMessage = FormRules.KeyRequiredMessage;

    public const string OverMessage = "Planlanandan fazlası raflanamaz. Fazlası için yeni liste açın.";

    public const string ClosedMessage = "Liste kapalı.";

    public const string NothingToShelveMessage = "Gelenler'de raflanacak mal yok.";

    public const string ReasonRequiredMessage = "Listeyi kapatma gerekçesini yazın.";

    /// <summary>
    /// The list id of a form's key: the first 16 bytes of SHA-256("putaway:" + company + ":" + key), so the same form sent
    /// again finds the same list.
    /// </summary>
    public static Guid IdFor(Guid companyId, string key) => FormRules.IdOf("putaway", companyId, key);

    public static string CodeFor(long number) => string.Create(CultureInfo.InvariantCulture, $"RL-{number:D6}");

    /// <summary>
    /// The shelves to suggest for a line, best first (K3): active shelves without a count lock that hold the product, one
    /// entry per shelf; those holding the line's condition first, then the larger quantity, then the shelf order. Areas
    /// (Gelenler, Hasarlı…) are never suggested.
    /// </summary>
    public static IReadOnlyList<ShelfOption> Suggestions(IEnumerable<ShelfHolding> holdings, Guid conditionId) =>
        [.. holdings
            .Where(h => h.Kind == BinKind.Shelf && h.IsActive && !h.CountLocked && h.Quantity > 0)
            .GroupBy(h => h.BinId)
            .Select(g => new ShelfOption(g.Key, g.First().Code, g.First().SortKey, g.Sum(h => h.Quantity), g.Any(h => h.ConditionId == conditionId)))
            .OrderByDescending(o => o.SameCondition)
            .ThenByDescending(o => o.Quantity)
            .ThenBy(o => o.SortKey, StringComparer.Ordinal)];

    /// <summary>
    /// Whether goods of Gelenler can be asked for by this source document: none at all, or a document that brings goods there.
    /// A putaway list brings none, and a kind that does not exist or a reference with half of it missing is no document.
    /// </summary>
    public static bool IsSource(DocumentRef source) => source.IsNone
        || (source.Id != Guid.Empty && source.Kind is not (DocumentKind.None or DocumentKind.PutawayList) && Enum.IsDefined(source.Kind));

    /// <summary>What may go into a new list (K2): Gelenler less what the open lists still plan, never below zero.</summary>
    public static decimal Available(decimal inIncoming, decimal inOpenLists) => Math.Max(0, inIncoming - inOpenLists);

    /// <summary>With a source document: what the source left after its open lists, and no more than all that is available.</summary>
    public static decimal AvailableFromSource(decimal sourced, decimal sourcedInOpenLists, decimal allAvailable) =>
        Math.Min(Available(sourced, sourcedInOpenLists), allAvailable);

    /// <summary>What a line may still shelve: planned less shelved, never below zero.</summary>
    public static decimal Left(decimal planned, decimal shelved) => Math.Max(0, planned - shelved);

    /// <summary>The remaining a screen shows (K6): what is left, but no more than Gelenler holds in the list's scope.</summary>
    public static decimal Remaining(decimal planned, decimal shelved, decimal inScope) => Math.Max(0, Math.Min(planned - shelved, inScope));

    /// <summary>
    /// What a list's lines make it now (K6): completed when every line is shelved; nothing left when every line not yet
    /// shelved has no goods in Gelenler; otherwise open (null).
    /// </summary>
    public static PutawayCloseKind? Evaluate(IEnumerable<PutawayLineState> lines)
    {
        var all = lines.ToList();
        if (all.All(l => l.Shelved >= l.Planned))
        {
            return PutawayCloseKind.Completed;
        }

        return all.Where(l => l.Shelved < l.Planned).All(l => l.InScope <= 0) ? PutawayCloseKind.NothingLeft : null;
    }

    /// <summary>
    /// The state a read repairs a list to: an open or completed list follows its lines (a reversal opens a completed one);
    /// a list closed by the user or for nothing left stays closed, so goods that come later never revive it.
    /// </summary>
    public static PutawayCloseKind? Repair(PutawayCloseKind? current, IEnumerable<PutawayLineState> lines) =>
        current is null or PutawayCloseKind.Completed ? Evaluate(lines) : current;

    /// <summary>
    /// Raflandı (K7): <paramref name="entered"/> is what the document's batches brought into Gelenler (movements standing,
    /// not reversed), <paramref name="inIncoming"/> what they hold there now.
    /// </summary>
    public static ShelvingState StateOf(decimal entered, decimal inIncoming) =>
        inIncoming > 0 ? ShelvingState.Waiting : entered > 0 ? ShelvingState.Shelved : ShelvingState.NothingToShelve;

    /// <summary>
    /// The batches a shelving takes from, by receipt date and then batch (K5): as much as <paramref name="wanted"/>, or what
    /// there is when there is less (the caller answers the shortfall).
    /// </summary>
    public static IReadOnlyList<(Guid BatchId, decimal Quantity)> Split(IEnumerable<BatchBalance> balances, decimal wanted)
    {
        var taken = new List<(Guid, decimal)>();
        var left = wanted;
        foreach (var balance in balances.Where(b => b.Quantity > 0).OrderBy(b => b.ReceiptDate).ThenBy(b => b.BatchId))
        {
            if (left <= 0)
            {
                break;
            }

            var take = Math.Min(left, balance.Quantity);
            taken.Add((balance.BatchId, take));
            left -= take;
        }

        return taken;
    }

    /// <summary>A shelving takes no more than the line has left (K5); the excess goes on a new list.</summary>
    public static string? CheckShelve(decimal quantity, decimal planned, decimal shelved) =>
        quantity > Left(planned, shelved) ? OverMessage : null;
}
