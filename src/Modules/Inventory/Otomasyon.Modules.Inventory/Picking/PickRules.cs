using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Picking;

/// <summary>A place the smart pick suggests for a product, in the pick order: the shelf, the batch, the condition and how much.</summary>
internal sealed record PickSpot(Guid BinId, string BinSortKey, Guid BatchId, Guid ConditionId, decimal Take);

/// <summary>A product a list plans: how much, where the smart pick would take it, and the condition of what no shelf covers.</summary>
internal sealed record PickWant(Guid ProductId, decimal Quantity, IReadOnlyList<PickSpot> Spots, Guid UncoveredConditionId);

/// <summary>A line of a new list; without a shelf the worker finds the goods ("Raf seçin").</summary>
internal sealed record PlannedPick(Guid ProductId, Guid? BinId, string? BinSortKey, Guid? BatchId, Guid ConditionId, decimal Quantity);

/// <summary>What a line stands at: planned, picked (from the ledger) and what its source still takes of the product.</summary>
internal readonly record struct PickLineState(decimal Planned, decimal Picked, decimal Takeable);

/// <summary>
/// The pick list rules that need no database (T2-04). A list holds and locks no stock: it plans what an order has
/// allocated, what was picked is read from the ledger, and what is left is bounded by what the order still takes.
/// </summary>
internal static class PickRules
{
    public const int CodeLength = 20;

    public const int NoteLength = 500;

    public const int ReasonLength = 500;

    public const string KeyRequiredMessage = "İşlem anahtarı gerekli.";

    public const string ReasonRequiredMessage = "Listeyi kapatma gerekçesini yazın.";

    public const string ClosedMessage = "Liste kapalı.";

    public const string NothingAllocatedMessage = "Siparişe tahsis edilmiş mal yok; önce \"Tahsis et\" ile mal ayırın.";

    public const string PickedMessage = "Bu satır toplanmış.";

    public const string OverMessage = "Satırda planlanandan fazlası toplanamaz.";

    /// <summary>
    /// The list id of a form's key: the first 16 bytes of SHA-256("picklist:" + company + ":" + key), so the same form sent
    /// again finds the same list.
    /// </summary>
    public static Guid IdFor(Guid companyId, string key) => Hashed($"picklist:{companyId:D}:{key}");

    /// <summary>The id of the list "Depodan getir" at the counter opens with its order, made from the form's key in the same way (T2-08, K10).</summary>
    public static Guid FetchIdFor(Guid companyId, string key) => Hashed($"picklist-order:{companyId:D}:{key}");

    private static Guid Hashed(string text)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return new Guid(hash.AsSpan(0, 16));
    }

    public static string CodeFor(long number) => string.Create(CultureInfo.InvariantCulture, $"TL-{number:D6}");

    /// <summary>
    /// The lines of a new list (K1, K4): one per product, shelf, batch and condition in the order the shelves are walked;
    /// what no shelf covers comes last, without a shelf.
    /// </summary>
    public static IReadOnlyList<PlannedPick> Plan(IEnumerable<PickWant> wants)
    {
        var lines = new List<PlannedPick>();
        foreach (var want in wants)
        {
            var left = want.Quantity;
            foreach (var spot in want.Spots)
            {
                var take = Math.Min(left, spot.Take);
                if (take <= 0)
                {
                    continue;
                }

                left -= take;
                var same = lines.FindIndex(l => l.ProductId == want.ProductId && l.BinId == spot.BinId && l.BatchId == spot.BatchId && l.ConditionId == spot.ConditionId);
                if (same >= 0)
                {
                    lines[same] = lines[same] with { Quantity = lines[same].Quantity + take };
                }
                else
                {
                    lines.Add(new PlannedPick(want.ProductId, spot.BinId, spot.BinSortKey, spot.BatchId, spot.ConditionId, take));
                }
            }

            if (left > 0)
            {
                lines.Add(new PlannedPick(want.ProductId, null, null, null, want.UncoveredConditionId, left));
            }
        }

        return [.. lines.OrderBy(l => l.BinId is null).ThenBy(l => l.BinSortKey, StringComparer.Ordinal)];
    }

    /// <summary>What a line still has to pick (K8): planned less picked, but no more than the order takes; never below zero.</summary>
    public static decimal Remaining(decimal planned, decimal picked, decimal takeable) => Math.Max(0m, Math.Min(planned - picked, takeable));

    /// <summary>A picking takes no more than the line planned (K7); null when it fits.</summary>
    public static string? CheckPick(decimal quantity, decimal planned, decimal picked) =>
        picked >= planned ? PickedMessage : picked + quantity > planned ? OverMessage : null;

    /// <summary>
    /// What a list's lines and source make it now (K10): completed when every line is picked; done when the source closed or
    /// takes nothing of the lines left; otherwise open (null).
    /// </summary>
    public static PickCloseKind? Evaluate(IReadOnlyCollection<PickLineState> lines, bool sourceOpen)
    {
        if (lines.All(l => l.Picked >= l.Planned))
        {
            return PickCloseKind.Completed;
        }

        return !sourceOpen || lines.All(l => Remaining(l.Planned, l.Picked, l.Takeable) <= 0) ? PickCloseKind.SourceDone : null;
    }

    /// <summary>
    /// The state a read, or the reversal of a picking (<paramref name="pickUndone"/>), repairs a list to: an open or completed
    /// list follows its lines; one its source ended opens only when a picking of it is undone, so an order that wants more
    /// later never revives it; one closed by hand stays closed. Whether the source already has another open list is the
    /// caller's to check.
    /// </summary>
    public static PickCloseKind? Repair(PickCloseKind? current, IReadOnlyCollection<PickLineState> lines, bool sourceOpen, bool pickUndone) =>
        current switch
        {
            PickCloseKind.Manual => current,
            PickCloseKind.SourceDone when !pickUndone => current,
            _ => Evaluate(lines, sourceOpen),
        };
}
