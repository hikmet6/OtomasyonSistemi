namespace Otomasyon.Modules.Reporting.Contracts;

/// <summary>What one location has of an idle card.</summary>
public sealed record IdleStockBranch(string BranchCode, decimal Quantity);

/// <summary>
/// Hareketsiz Stok (T2-11): a card with goods on the shelves or in Gelenler (allocated ones too) that nobody asked for in
/// the period, over the locations the filter keeps, in its base unit. <see cref="OldestReceipt"/> is the receipt date of its
/// oldest goods; a transfer keeps it. <see cref="LastDemandAt"/> is the last Satış, Teslim or İç kullanım at any location the user
/// may see, null when there was none; <see cref="IdleDays"/> counts from it, or from <see cref="OldestReceipt"/> without one. No
/// price and no cost, for anyone.
/// </summary>
public sealed record IdleStockRow(
    Guid ProductId,
    string InternalCode,
    string Designation,
    string? BrandName,
    bool ProductIsActive,
    string BaseUnit,
    decimal Quantity,
    IReadOnlyList<IdleStockBranch> ByBranch,
    DateOnly OldestReceipt,
    DateTimeOffset? LastDemandAt,
    int IdleDays);

/// <summary>
/// A page of Hareketsiz Stok; the total is exact. <see cref="RecordedSince"/> is the Istanbul day of the first movement at the
/// locations the user may see, null when there is none: a longer period cannot be judged. <see cref="AllLocations"/> is false
/// when the business has locations the user may not see, whose sales are then not counted.
/// </summary>
public sealed record IdleStockList(IReadOnlyList<IdleStockRow> Items, int Total, DateOnly? RecordedSince, bool AllLocations);

/// <summary>
/// Açık / Eski Muhafazalı (T2-11): one balance on a shelf or in Gelenler whose storage condition is neither the default nor
/// "Belirtilmemiş". <see cref="AgeDays"/> counts from the receipt date; the day the packaging was opened is not recorded.
/// </summary>
public sealed record OpenPackagingRow(
    Guid ProductId,
    string InternalCode,
    string Designation,
    string? BrandName,
    bool ProductIsActive,
    string BranchCode,
    string Place,
    string Condition,
    DateOnly ReceiptDate,
    int AgeDays,
    string? LotNo,
    decimal Quantity,
    string BaseUnit);

/// <summary>A page of Açık / Eski Muhafazalı; the total is exact.</summary>
public sealed record OpenPackagingList(IReadOnlyList<OpenPackagingRow> Items, int Total);

/// <summary>
/// Süresi Dolan Ayırmalar (T2-11): the goods of one card that an Ayırma past its last day still holds in Ayrılanlar or
/// Gidecekler. <see cref="ExpiresAt"/> is its last day, <see cref="DaysOverdue"/> the days since.
/// </summary>
public sealed record ExpiredReservationRow(
    Guid OrderId,
    string Code,
    string BranchCode,
    string PartyName,
    DateOnly ExpiresAt,
    int DaysOverdue,
    Guid ProductId,
    string InternalCode,
    string Designation,
    string? BrandName,
    bool ProductIsActive,
    decimal Quantity,
    string BaseUnit);

/// <summary>A page of Süresi Dolan Ayırmalar; the total is exact.</summary>
public sealed record ExpiredReservationList(IReadOnlyList<ExpiredReservationRow> Items, int Total);
