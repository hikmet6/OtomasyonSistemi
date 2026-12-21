namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>
/// One write of a batch's purchase price (Fiyat düzeltmesi, T2-01 K10): the price written, the one it replaced (empty when
/// the price was filled for the first time) and who wrote it when. Only added, never changed.
/// </summary>
public sealed record BatchCostChange(
    int Sequence,
    decimal UnitCost,
    string Currency,
    decimal? Rate,
    decimal? PreviousUnitCost,
    string? PreviousCurrency,
    decimal? PreviousRate,
    DateTimeOffset CreatedAt,
    Guid? CreatedBy,
    string? CreatedByName);

/// <summary>
/// A batch's purchase price as it stands (<c>GET /api/stock/batches/{id}/cost</c>): per base unit, the latest correction or
/// else the price it came in with (empty when none was entered). <see cref="Sequence"/> is the number of corrections; a write
/// sends it back, so two writes from the same price end in one change and one conflict. <see cref="CanWrite"/>: the caller
/// may write now (an empty price with the cost permission, a written one with the change permission, İşlem access where
/// the batch came in).
/// </summary>
public sealed record BatchCostDetail(
    Guid BatchId,
    Guid ProductId,
    DateOnly ReceiptDate,
    string? LotNo,
    decimal? UnitCost,
    string? Currency,
    decimal? Rate,
    int Sequence,
    bool CanWrite,
    IReadOnlyList<BatchCostChange> History);

/// <summary>Writes a batch's purchase price per base unit; never empty (0 is a price). <see cref="Sequence"/> is the one the caller read.</summary>
public sealed record SetBatchCostRequest(decimal? UnitCost, string? Currency = null, decimal? Rate = null, int Sequence = 0);
