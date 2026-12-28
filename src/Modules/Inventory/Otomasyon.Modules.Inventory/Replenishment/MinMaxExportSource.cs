using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Replenishment;

/// <summary>
/// "Excel'e aktar" for Min Altı / Maks Üstü (T2-07, K10): the rows of the screen under its filters (<c>branchId</c>,
/// <c>kind</c>, <c>q</c>), in one snapshot, with the permission of the stock files.
/// </summary>
internal sealed class MinMaxExportSource(ReplenishmentService replenishment, InventoryExportSnapshot snapshot) : ListExportSource
{
    public override string Key => "min-alti-maks-ustu";

    public override string Title => "Min Altı - Maks Üstü";

    public override string ExportPermission => InventoryPermissions.StockExport;

    public override string ViewPermission => InventoryPermissions.StockView;

    public override Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(
        [
            new ExcelColumn("Lokasyon", ExcelColumnKind.Code), new ExcelColumn("İç kod", ExcelColumnKind.Code), new ExcelColumn("Marka"),
            new ExcelColumn("Tam kod", ExcelColumnKind.Code), new ExcelColumn("Satılabilir", ExcelColumnKind.Number), new ExcelColumn("Yolda", ExcelColumnKind.Number),
            new ExcelColumn("İstenen", ExcelColumnKind.Number), new ExcelColumn("Eldeki", ExcelColumnKind.Number), new ExcelColumn("Min", ExcelColumnKind.Number),
            new ExcelColumn("Maks", ExcelColumnKind.Number), new ExcelColumn("Fark", ExcelColumnKind.Number), new ExcelColumn("Birim"),
            new ExcelColumn("Aktif", ExcelColumnKind.Boolean),
        ]);

    protected override Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken) =>
        snapshot.PageAsync(int.MaxValue, async () =>
        {
            var list = InventoryExport.Checked(await replenishment.EveryLevelAsync(context.Id("branchId"), context.Text("kind"), context.Text("q"), cancellationToken));
            return [.. list.Items.Select(r => (IReadOnlyList<object?>)
            [
                r.BranchCode, r.InternalCode, r.BrandName, r.Designation, r.Available, r.OnTheWay, r.Requested, r.OnHand, r.Min, r.Max, r.Difference, r.BaseUnitName, r.IsActive,
            ])];
        }, cancellationToken);
}
