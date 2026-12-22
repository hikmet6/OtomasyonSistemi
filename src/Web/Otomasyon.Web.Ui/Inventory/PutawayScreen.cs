using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>What the putaway screens decide by themselves (T2-02), apart from the pages so it can be tested.</summary>
public static class PutawayScreen
{
    /// <summary>
    /// Whether a live signal concerns an open list's screen (K10): a putaway signal names the list; a stock signal names its
    /// movement instead, so it counts when it touches one of the list's products at the list's location; while no list is
    /// shown (not found, not the user's) stock says nothing about it.
    /// </summary>
    public static bool Concerns(LiveSignal signal, Guid listId, PutawayDetail? shown) =>
        signal.Topic == LiveTopic.Putaway
            ? signal.Wide || signal.DocumentId is null || signal.DocumentId == listId
            : shown is not null
                && LiveMatch.Concerns(signal, shown.Header.BranchId) && LiveMatch.TouchesAny(signal, shown.Lines.Select(l => l.ProductId));

    /// <summary>
    /// Whether a live signal concerns an open receipt's screen: a receiving signal names the receipt; stock of its products at
    /// its location counts once it had goods to shelve, for "Raflandı" and the new-list button (a shelving, its reversal, a
    /// sale from Gelenler). Before the control stock says nothing about the receipt. An order of its products changes the
    /// orders that wait for them (T2-03).
    /// </summary>
    public static bool ReceiptConcerns(LiveSignal signal, Guid receiptId, ReceiptDetail? shown) =>
        signal.Topic == LiveTopic.Receiving
            ? signal.Wide || signal.DocumentId is null || signal.DocumentId == receiptId
            : shown is not null && (signal.Topic == LiveTopic.Reservations || shown.Shelving != ShelvingState.NothingToShelve)
                && LiveMatch.Concerns(signal, shown.BranchId) && LiveMatch.TouchesAny(signal, shown.Lines.Select(l => l.ProductId));

    /// <summary>
    /// Where the new-list form starts: the location the link names, when one may operate there (else a plain refusal, not
    /// another location's Gelenler); without one, the remembered location, then the first. When the locations could not be
    /// read (<paramref name="operable"/> null), nowhere, with the read's own <paramref name="readError"/>.
    /// </summary>
    public static (Guid? BranchId, string? Problem) StartAt(Guid? asked, IReadOnlyList<Guid>? operable, Guid? remembered, string? readError = null)
    {
        if (operable is null)
        {
            return (null, readError);
        }

        if (asked is { } wanted)
        {
            return operable.Contains(wanted) ? (wanted, null) : (null, PutawayTexts.NoOperate);
        }

        return (remembered ?? (operable.Count > 0 ? operable[0] : null), null);
    }

    /// <summary>Whether a list may be opened at a location; when the locations could not be read (null) the server decides.</summary>
    public static bool MayOpenAt(IReadOnlyCollection<Guid>? operable, Guid branchId) => operable?.Contains(branchId) != false;

    /// <summary>The shelf the scan panel offers for a line (K3): the stored suggestion while it can be used, else the first current one.</summary>
    public static string? ShelfToOffer(PutawayLine? line) =>
        line is { SuggestionUsable: true } ? line.SuggestedBinCode : line?.Alternatives.FirstOrDefault()?.Code;

    /// <summary>Why the shelf that was read takes no shelving: a counted one never does, whatever the count-lock setting says (K5).</summary>
    public static string? ShelfProblem(BinInfo? bin) => bin is { CountLocked: true } ? PutawayTexts.CountedShelf : null;
}
