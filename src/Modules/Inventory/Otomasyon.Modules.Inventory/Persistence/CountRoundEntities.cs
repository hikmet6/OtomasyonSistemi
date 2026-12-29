namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>
/// The full count of a location (Tam sayım, T2-10, K7): a thin record above the counts of its places. It locks nothing and writes no
/// stock, and no count refers to it: while it is open its places are read from the shelves and the counts, by when they were
/// finished. <see cref="Id"/> is made from the form's key. An ended one may be deleted, its rows with it (issue 14).
/// </summary>
internal sealed class CountRound
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary><c>TS-000001</c>; unique in the company, from the <c>CountRoundCodes</c> sequence, never given twice.</summary>
    public string Code { get; set; } = string.Empty;

    public Guid BranchId { get; set; }

    public string? Note { get; set; }

    /// <summary>A place finished from this moment on is counted (K9).</summary>
    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    /// <summary>Null while it is open; one open per location. Never opened again.</summary>
    public DateTimeOffset? ClosedAt { get; set; }

    public Guid? ClosedBy { get; set; }
}

/// <summary>
/// A place of an ended full count (K11), written when it ends: what an ended one shows is read from here, so what becomes of the
/// shelf later does not change it.
/// </summary>
internal sealed class CountRoundShelf
{
    public Guid RoundId { get; set; }

    /// <summary>No foreign key: a shelf that never held goods may still be deleted.</summary>
    public Guid BinId { get; set; }

    /// <summary>The code it had when the full count ended.</summary>
    public string BinCode { get; set; } = string.Empty;

    /// <summary>The count that counted it; null when nobody did.</summary>
    public Guid? CountId { get; set; }
}
