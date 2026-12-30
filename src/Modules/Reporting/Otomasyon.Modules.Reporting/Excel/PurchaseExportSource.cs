using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Modules.Reporting.Purchasing;

namespace Otomasyon.Modules.Reporting.Excel;

/// <summary>
/// Alım Önerisi (T2-12), the screen's whole list in its order: a row for each group with the group's figures, and under it one
/// for each card with the card's. The figures of the two never stand in one row, so the sum of a column
/// counts nothing twice; the group, its root category and the unit stand in both.
/// </summary>
internal sealed class PurchaseExportSource(PurchaseQueries queries) : ListExportSource
{
    /// <summary>How many columns only a group row fills after "Birim" ("Hedef ay" to "Önerilen alım"), and how many only a card row does.</summary>
    private const int GroupFigures = 14;

    private const int CardFigures = 9;

    public override string Key => "alim-onerisi";

    public override string Title => "Alım Önerisi";

    public override string ExportPermission => InventoryPermissions.PurchaseSuggestionExport;

    public override string ViewPermission => InventoryPermissions.PurchaseSuggestionView;

    public override Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult(ReportExport.Columns(
            new ExcelColumn("Eşdeğer grup"), new ExcelColumn("Ana kategori"), new ExcelColumn("Birim"),
            new ExcelColumn("Hedef ay", ExcelColumnKind.Integer), new ExcelColumn("Veri günü (90)", ExcelColumnKind.Integer),
            Number("Aylık ort. (30 gün)"), Number("Aylık ort. (90 gün)"), Number("Aylık ort. (365 gün)"), Number("Bekleyen sipariş"),
            Number("Raf + Gelenler"), Number("Tahsisli"), Number("Yolda"), Number("Gidecekler (transfer)"), Number("Rafa geri alınacak"), Number("Kontrolde"),
            Number("Eldeki"), Number("Önerilen alım"),
            new ExcelColumn("İç kod", ExcelColumnKind.Code), new ExcelColumn("Tam kod", ExcelColumnKind.Code), new ExcelColumn("Marka"), new ExcelColumn("Kart durumu"),
            Number("Satış (30 gün)"), Number("Satış (90 gün)"), Number("Satış (365 gün)"), Number("Kart bekleyen"), Number("Kart eldeki")));

    protected override Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken) =>
        ReportExport.CheckedAsync<IReadOnlyList<IReadOnlyList<object?>>>(async () =>
        {
            var (rows, dataDays) = await queries.RowsAsync(PurchaseFilter.Read(ReportExport.Query(context)), cancellationToken);
            return [.. rows.SelectMany(r => r.Cards.Select(c => CardRow(r, c)).Prepend(GroupRow(r, dataDays.Last90)))];
        });

    private static IReadOnlyList<object?> GroupRow(PurchaseSuggestionRow r, int dataDays) =>
    [
        r.Label, r.RootCategoryName, r.BaseUnit, r.TargetMonths, dataDays, r.Monthly30, r.Monthly90, r.Monthly365, r.Waiting,
        r.Stock.Shelf, r.Stock.Allocated, r.Stock.OnTheWay, r.Stock.Outgoing, r.Stock.PutBack, r.Stock.InControl, r.Stock.OnHand, r.Suggestion,
        .. new object?[CardFigures],
    ];

    private static IReadOnlyList<object?> CardRow(PurchaseSuggestionRow r, PurchaseCard c) =>
    [
        r.Label, r.RootCategoryName, r.BaseUnit, .. new object?[GroupFigures],
        c.InternalCode, c.Designation, c.BrandName, c.IsActive ? "Aktif" : "Pasif", c.Sales30, c.Sales90, c.Sales365, c.Waiting, c.Stock.OnHand,
    ];

    private static ExportColumn Number(string header) => new ExcelColumn(header, ExcelColumnKind.Number);
}
