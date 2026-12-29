namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>
/// Goods of one batch and condition that lie in the areas of a document (Gidecekler, Ayrılanlar) and came from one shelf, in base
/// units (T2-09, K6). <see cref="PreviousBinCode"/> is that shelf; null when nothing was picked for the document at this location (goods
/// that came from another one). <see cref="SuggestedBinId"/> is where they are best put back: the previous shelf, or the place the
/// product lies at now; Gelenler when the previous shelf takes no goods, <see cref="Reason"/> then saying why ("AB01 sayımda").
/// </summary>
public sealed record PutBackRow(
    Guid ProductId,
    string InternalCode,
    string Designation,
    string BaseUnitName,
    bool BaseUnitAllowsFraction,
    decimal Quantity,
    Guid BatchId,
    DateOnly ReceiptDate,
    Guid ConditionId,
    string ConditionName,
    bool TracksCondition)
{
    public Guid? PreviousBinId { get; init; }

    public string? PreviousBinCode { get; init; }

    public Guid? SuggestedBinId { get; init; }

    public string? SuggestedBinCode { get; init; }

    /// <summary>The suggested place takes no goods now either (Gelenler while it is counted): there is no better one, so it is not offered with a tap.</summary>
    public bool SuggestedBlocked { get; init; }

    public string? Reason { get; init; }
}

/// <summary>
/// A document with goods that go back to a shelf (Rafa geri alınacak, T2-09, K1): a cancelled or lowered order, or a transfer that was
/// picked for an order cancelled since. A transfer names its order and never the customer, who is the business of the other location.
/// </summary>
public sealed record PutBackDocument(
    DocumentKind Kind, Guid Id, string Code, Guid BranchId, string BranchCode, bool IsCancelled, IReadOnlyList<PutBackRow> Rows)
{
    /// <summary>The customer of an order; null for a transfer.</summary>
    public string? PartyName { get; init; }

    /// <summary>The order a transfer was picked for; null for an order.</summary>
    public string? OrderCode { get; init; }
}

/// <summary>What the user can put back, by location and document.</summary>
public sealed record PutBackList(IReadOnlyList<PutBackDocument> Documents);

/// <summary>The words of the list, for the screen and the file.</summary>
public static class PutBackTexts
{
    public const string Title = "Rafa geri alınacak";

    public const string Lowered = "Azaltıldı";

    /// <summary>A transfer is not cancelled itself, but the order it was picked for.</summary>
    public const string ItsOrderCancelled = "Sipariş iptal edildi";

    /// <summary>Why the goods of a document go back.</summary>
    public static string Why(PutBackDocument document) =>
        document.Kind == DocumentKind.Transfer ? ItsOrderCancelled : document.IsCancelled ? OrderTexts.Cancelled : Lowered;
}

/// <summary>How many documents the list has, for Bekleyen İşler.</summary>
public sealed record PutBackSummary(int Documents);
