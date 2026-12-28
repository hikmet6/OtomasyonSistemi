using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>A balance the smart pick may take goods from, with what the order needs to know about it.</summary>
internal sealed record PickCandidate(
    Guid QuantId,
    Guid ProductId,
    Guid BranchId,
    Guid BinId,
    BinKind BinKind,
    string BinSortKey,
    string BinCode,
    Guid BatchId,
    DateOnly ReceiptDate,
    Guid ConditionId,
    int ConditionPriority,
    decimal Quantity,
    DocumentRef Document,
    bool CountPending = false);

/// <summary>One balance the pick takes from and how much.</summary>
internal sealed record Pick(PickCandidate Candidate, decimal Take);

/// <summary>
/// The smart pick order (plan §5, a suggestion, not a rule): the operating location first, then the shelves that do not wait
/// for a count before those that do (T2-05, K7: goods were not found there, so they come last, all of them), then the storage condition
/// (a smaller priority first: open goods before boxed ones), then the receipt date (older first), then shelves before
/// Gelenler, then bins in natural code order. Of a document's own areas Gidecekler is emptied before Ayrılanlar, whatever
/// lies in them (T2-04, K12): what was picked leaves first. Codes compare ordinally, so the order is the same under every culture.
/// </summary>
internal static class PickOrder
{
    public static IReadOnlyList<PickCandidate> Sort(IEnumerable<PickCandidate> candidates, Guid? preferredBranchId) =>
        [.. candidates
            .OrderBy(c => preferredBranchId is { } preferred && c.BranchId == preferred ? 0 : 1)
            .ThenBy(c => c.CountPending)
            .ThenBy(c => AreaRank(c.BinKind))
            .ThenBy(c => c.ConditionPriority)
            .ThenBy(c => c.ReceiptDate)
            .ThenBy(c => KindRank(c.BinKind))
            .ThenBy(c => c.BinSortKey, StringComparer.Ordinal)
            .ThenBy(c => c.BinCode, StringComparer.Ordinal)
            .ThenBy(c => c.BatchId)
            .ThenBy(c => c.QuantId)];

    /// <summary>Takes from the sorted balances in turn until <paramref name="quantity"/> is met (or they run out).</summary>
    public static IReadOnlyList<Pick> Allocate(IReadOnlyList<PickCandidate> sorted, decimal quantity)
    {
        var picks = new List<Pick>();
        var remaining = quantity;
        foreach (var candidate in sorted)
        {
            if (remaining <= 0)
            {
                break;
            }

            if (candidate.Quantity <= 0)
            {
                continue;
            }

            var take = Math.Min(candidate.Quantity, remaining);
            picks.Add(new Pick(candidate, take));
            remaining -= take;
        }

        return picks;
    }

    /// <summary>The document areas in the order they are emptied; a shelf and the areas without documents come alike.</summary>
    private static int AreaRank(BinKind kind) => kind switch
    {
        BinKind.Outgoing => 1,
        BinKind.Reserved => 2,
        BinKind.InTransit => 3,
        _ => 0,
    };

    private static int KindRank(BinKind kind) => kind switch
    {
        BinKind.Shelf => 0,
        BinKind.Incoming => 1,
        _ => 2,
    };
}
