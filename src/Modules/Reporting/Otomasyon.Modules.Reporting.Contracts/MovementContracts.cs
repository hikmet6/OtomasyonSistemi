namespace Otomasyon.Modules.Reporting.Contracts;

/// <summary>
/// One movement of Hareket Geçmişi's Liste (issue 15): who (<see cref="UserName"/>), when (<see cref="CreatedAt"/>), with
/// which document (<see cref="Document"/>) and what (<see cref="Products"/>, the first three lines). The texts are written
/// by the server, as the Excel file writes them. <see cref="Kind"/> and <see cref="DocumentKind"/> are the numbers of
/// Inventory's <c>MovementKind</c> and <c>DocumentKind</c>. No price or cost at this level.
/// </summary>
public sealed record MovementRow(
    Guid Id,
    DateTimeOffset CreatedAt,
    int Kind,
    string KindName,
    string? Reason,
    string? Note,
    Guid? UserId,
    string? UserName,
    Guid? PartyId,
    string? PartyCode,
    string? PartyName,
    int DocumentKind,
    Guid DocumentId,
    string Document,
    string? DocumentLink,
    Guid? BranchId,
    string? BranchCode,
    int LineCount,
    string Products,
    Guid? ReversesMovementId,
    Guid? ReversedByMovementId)
{
    /// <summary>The location the goods arrived at, when the movement is at two (a transfer taken over, T2-06); null for every other movement.</summary>
    public Guid? ToBranchId { get; init; }

    public string? ToBranchCode { get; init; }
}

/// <summary>
/// A page of movements, the latest first. <see cref="Total"/> counts at most <see cref="ReportLimits.MovementTotalCap"/>;
/// past it <see cref="TotalIsCapped"/> is true and the screen says "10.000+".
/// </summary>
public sealed record MovementList(IReadOnlyList<MovementRow> Items, int Total, bool TotalIsCapped);

/// <summary>
/// A user who wrote movements: the choices of the user filter. The sign-in name is half of a credential pair, so it comes
/// only to a caller who may see the users (<c>Identity.Users.View</c>); otherwise it is null (review 15, platform M2).
/// </summary>
public sealed record MovementUserInfo(Guid Id, string? UserName, string FullName);

/// <summary>The fixed limits of the reports (issue 15; code constants).</summary>
public static class ReportLimits
{
    public const int DefaultTake = 50;

    public const int MaxTake = 200;

    /// <summary>A movement report counts up to this many rows; beyond, the total reads "10.000+".</summary>
    public const int MovementTotalCap = 10_000;

    /// <summary>Shortest text a code filter takes.</summary>
    public const int MinTextLength = 2;

    /// <summary>Longest document code the document filter takes.</summary>
    public const int MaxDocumentLength = 20;
}

/// <summary>
/// A price as a report shows it: the amount, its currency (TRY unless said) and the rate of a foreign currency. Only the
/// holder of the right permission ever receives one (K2); for anybody else the field is not in the answer at all.
/// </summary>
public sealed record ReportPrice(decimal Amount, string Currency, decimal? Rate);

/// <summary>
/// One ledger line of Hareket Geçmişi's Ayrıntılı Liste and of a movement's detail (issue 15): the movement's who, when
/// and document, the card, the quantity in base units and as entered (<see cref="QuantityText"/>: "2 Koli (= 24 Adet)"),
/// and where from and where to (<see cref="Source"/> → <see cref="Target"/>: "AA01 · DEPO1 · Kutulu", "—" for none).
/// The bin id of a side is null too when the caller may not see its location (the other end of a transfer).
/// <see cref="PurchasePrice"/> is an entry's or opening's line price, for <c>Inventory.Cost.View</c> only;
/// <see cref="SalePrice"/> a sale's, for <c>Inventory.Price.View</c> only; <see cref="UnitCost"/> the batch's cost, for
/// <c>Inventory.Cost.View</c> only. None of them is ever written for anybody else,
/// nor on a reversal's line.
/// </summary>
public sealed record MovementLineRow(
    Guid MovementId,
    int LineNo,
    DateTimeOffset CreatedAt,
    int Kind,
    string KindName,
    string? Reason,
    Guid? UserId,
    string? UserName,
    Guid? PartyId,
    string? PartyCode,
    string? PartyName,
    int DocumentKind,
    Guid DocumentId,
    string Document,
    string? DocumentLink,
    Guid? BranchId,
    string? BranchCode,
    Guid ProductId,
    string InternalCode,
    string Designation,
    decimal Quantity,
    string BaseUnit,
    decimal? EnteredQuantity,
    string? EnteredUnit,
    string QuantityText,
    Guid? FromBinId,
    string Source,
    Guid? ToBinId,
    string Target,
    string? Condition,
    DateOnly? ReceiptDate,
    string? LotNo,
    Guid? ReversesMovementId,
    Guid? ReversedByMovementId)
{
    /// <summary>The card's brand: with the full code it names the card (Marka + Tam kod), review 15 M5.</summary>
    public string? BrandName { get; init; }

    /// <summary>The location the goods arrived at, when the movement is at two (a transfer taken over, T2-06); null for every other movement.</summary>
    public Guid? ToBranchId { get; init; }

    public string? ToBranchCode { get; init; }

    /// <summary>The line's batch: the movement detail's price dialog writes its purchase price (T2-01, K10).</summary>
    public Guid BatchId { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ReportPrice? PurchasePrice { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ReportPrice? SalePrice { get; init; }

    /// <summary>The cost of the line's batch (<c>Batch.UnitCost</c>), for <c>Inventory.Cost.View</c> only.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ReportPrice? UnitCost { get; init; }
}

/// <summary>A page of ledger lines, the latest movement first and its lines in order; the total is capped like <see cref="MovementList"/>'s.</summary>
public sealed record MovementLineList(IReadOnlyList<MovementLineRow> Items, int Total, bool TotalIsCapped);

/// <summary>
/// One movement with a page of its lines (an opening part has 500): <see cref="LineTotal"/> is how many it has.
/// <see cref="CanReverse"/>: the caller may reverse it here and now (the permission, İşlem access at its location, not a
/// reversal, not reversed yet).
/// </summary>
public sealed record MovementDetail(MovementRow Header, IReadOnlyList<MovementLineRow> Lines, int LineTotal, bool CanReverse);

/// <summary>
/// A location the reports may show to the caller (K1), in code order. <see cref="CanOperate"/>: the caller has İşlem
/// access there, so the screens offer "Geri al" on its movements (with the permission).
/// </summary>
public sealed record ReportBranchInfo(Guid Id, string Code, string Name, bool CanOperate);
