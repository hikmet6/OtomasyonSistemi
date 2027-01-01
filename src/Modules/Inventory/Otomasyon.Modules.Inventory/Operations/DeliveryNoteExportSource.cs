using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>
/// Teslim fişleri as Excel (T2-04, K24): a row for each product of a slip, with the screen's filters (<c>branchId</c>,
/// <c>partyId</c>, <c>orderId</c>, <c>source</c>, <c>q</c>, <c>from</c>, <c>to</c>, <c>missingRate</c>). The price is the one that stands and
/// its columns are not in the file without the price permission. The screen pages slips, so the rows are read whole.
/// </summary>
internal sealed class DeliveryNoteExportSource(DeliveryNoteService notes, InventoryExportSnapshot snapshot) : ListExportSource
{
    public override string Key => "teslim-fisleri";

    public override string Title => "Teslim fişleri";

    public override string ExportPermission => DeliveryNotePermissions.Export;

    public override string ViewPermission => DeliveryNotePermissions.View;

    public override Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(
        [
            new ExcelColumn("Fiş no", ExcelColumnKind.Code), new ExcelColumn("Tarih", ExcelColumnKind.Date), new ExcelColumn("Tür"), new ExcelColumn("Durum"),
            new ExcelColumn("Lokasyon kodu", ExcelColumnKind.Code), new ExcelColumn("Cari kodu", ExcelColumnKind.Code), new ExcelColumn("Müşteri"),
            new ExcelColumn("Sipariş no", ExcelColumnKind.Code), new ExcelColumn("Teslim alan"), new ExcelColumn("Teslim eden"),
            new ExcelColumn("Ürün kodu", ExcelColumnKind.Code), new ExcelColumn("Tanım"), new ExcelColumn("Marka"),
            new ExcelColumn("Miktar", ExcelColumnKind.Number), new ExcelColumn("Birim"),
            new ExportColumn(new ExcelColumn("Satış fiyatı", ExcelColumnKind.Number), InventoryPermissions.PriceView),
            new ExportColumn(new ExcelColumn("Para birimi", ExcelColumnKind.Code), InventoryPermissions.PriceView),
            new ExportColumn(new ExcelColumn("Kur", ExcelColumnKind.Number), InventoryPermissions.PriceView),
            new ExportColumn(new ExcelColumn("Kur durumu"), InventoryPermissions.PriceView),
        ]);

    protected override Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken) =>
        snapshot.EveryPageAsync(async (skip, take) =>
        {
            var page = InventoryExport.Checked(await notes.WithLinesAsync(
                new DeliveryNoteFilter(
                    context.Id("branchId"), context.Id("partyId"), context.Id("orderId"), context.Text("source"), context.Text("q"),
                    context.Date("from"), context.Date("to"), context.Flag("missingRate") ?? false),
                skip, take, cancellationToken));
            return (page.Count, page.SelectMany(n => n.Lines.Select(l => (IReadOnlyList<object?>)
            [
                n.Note.Code, n.Note.CreatedAt, DeliveryNoteTexts.Source(n.Note.OrderId is not null), n.Note.IsCancelled ? DeliveryNoteTexts.Cancelled : null,
                n.Note.BranchCode, n.Note.PartyCode, n.Note.PartyName, n.Note.OrderCode, n.Note.ReceivedBy, n.Note.CreatedByName,
                l.InternalCode, l.Designation, l.BrandName, l.Quantity, l.BaseUnitName, l.UnitPrice, l.Currency ?? (l.Rates is [var one] ? one.Currency : null), l.Rate, DeliveryNoteTexts.RateState(l),
            ])));
        }, cancellationToken);
}
