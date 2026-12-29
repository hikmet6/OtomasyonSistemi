using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.PutBacks;

/// <summary>"Excel'e aktar" of "Rafa Geri Al" (T2-09): a row for each row of the screen, with its filter (<c>branchId</c>).</summary>
internal sealed class PutBackExportSource(PutBackService putBacks, InventoryExportSnapshot snapshot) : ListExportSource
{
    public override string Key => "rafa-geri-al";

    public override string Title => "Rafa geri alınacak";

    public override string ExportPermission => PickListPermissions.Export;

    public override string ViewPermission => InventoryPermissions.ReservationsView;

    public override Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(
        [
            new ExcelColumn("Belge no", ExcelColumnKind.Code), new ExcelColumn("Sipariş no", ExcelColumnKind.Code), new ExcelColumn("Müşteri"),
            new ExcelColumn("Lokasyon kodu", ExcelColumnKind.Code), new ExcelColumn("Neden"), new ExcelColumn("Ürün kodu", ExcelColumnKind.Code),
            new ExcelColumn("Tanım"), new ExcelColumn("Miktar", ExcelColumnKind.Number), new ExcelColumn("Birim"),
            new ExcelColumn("Parti tarihi", ExcelColumnKind.Date), new ExcelColumn("Muhafaza"), new ExcelColumn("Önceki raf", ExcelColumnKind.Code),
            new ExcelColumn("Önerilen raf", ExcelColumnKind.Code), new ExcelColumn("Açıklama"),
        ]);

    protected override Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken) =>
        snapshot.ReadAsync<IReadOnlyList<IReadOnlyList<object?>>>(async () =>
        {
            var list = InventoryExport.Checked(await putBacks.ListAsync(context.Id("branchId"), cancellationToken));
            return [.. list.Documents.SelectMany(d => d.Rows.Select(r => (IReadOnlyList<object?>)
            [
                d.Code, d.OrderCode, d.PartyName, d.BranchCode, PutBackTexts.Why(d.IsCancelled), r.InternalCode, r.Designation, r.Quantity, r.BaseUnitName,
                r.ReceiptDate, r.TracksCondition ? r.ConditionName : null, r.PreviousBinCode, r.SuggestedBinCode, r.Reason,
            ]))];
        }, cancellationToken);
}
