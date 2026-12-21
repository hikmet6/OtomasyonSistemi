using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Receiving;

/// <summary>
/// "Excel'e aktar" for the goods receipts (T2-01, K14, K16): <see cref="InventoryPermissions.ReceivingExport"/> with
/// <see cref="InventoryPermissions.ReceivingView"/>. Each file is its screen, read through the receipt service with the
/// screen's filters (the same location access), in pages of the service.
/// </summary>
internal static class ReceiptExport
{
    public static Task<IReadOnlyList<ExportColumn>> Columns(params ExportColumn[] columns) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(columns);
}

/// <summary>Mal Kabul, Liste: one row per receipt.</summary>
internal sealed class ReceiptExportSource(ReceiptService receipts) : IExportSource
{
    public string Key => "mal-kabuller";

    public string Title => "Mal kabuller";

    public string ExportPermission => InventoryPermissions.ReceivingExport;

    public string ViewPermission => InventoryPermissions.ReceivingView;

    public int PageSize => ReceiptService.MaxTake;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        ReceiptExport.Columns(
            new ExcelColumn("Mal kabul no", ExcelColumnKind.Code), new ExcelColumn("Lokasyon", ExcelColumnKind.Code), new ExcelColumn("Tedarikçi"),
            new ExcelColumn("Belge no", ExcelColumnKind.Code), new ExcelColumn("Geliş tarihi", ExcelColumnKind.Date), new ExcelColumn("Durum"),
            new ExcelColumn("Satır sayısı", ExcelColumnKind.Integer), new ExcelColumn("Açık uyuşmazlık", ExcelColumnKind.Integer),
            new ExcelColumn("Kapanış", ExcelColumnKind.Date));

    public async Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken)
    {
        var list = InventoryExport.Checked(await receipts.ListAsync(
            context.Id("branchId"), context.Text("state"), context.Id("supplierId"), context.Date("from"), context.Date("to"), context.Id("productId"),
            context.Text("q"), skip, take, cancellationToken));
        return [.. list.Items.Select(r => (IReadOnlyList<object?>)
        [
            r.Code, r.BranchCode, r.SupplierName, r.ExternalNo, r.ArrivalDate, r.StateText, r.LineCount, r.OpenDiscrepancies, r.ClosedAt,
        ])];
    }
}

/// <summary>Mal Kabul, Ayrıntılı Liste: one row per line, no price.</summary>
internal sealed class ReceiptLineExportSource(ReceiptService receipts) : IExportSource
{
    public string Key => "mal-kabul-kalemleri";

    public string Title => "Mal kabul kalemleri";

    public string ExportPermission => InventoryPermissions.ReceivingExport;

    public string ViewPermission => InventoryPermissions.ReceivingView;

    public int PageSize => ReceiptService.MaxTake;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        ReceiptExport.Columns(
            new ExcelColumn("Mal kabul no", ExcelColumnKind.Code), new ExcelColumn("Lokasyon", ExcelColumnKind.Code), new ExcelColumn("Tedarikçi"),
            new ExcelColumn("Belge no", ExcelColumnKind.Code), new ExcelColumn("Geliş tarihi", ExcelColumnKind.Date), new ExcelColumn("Durum"),
            new ExcelColumn("Satır", ExcelColumnKind.Integer), new ExcelColumn("İç kod", ExcelColumnKind.Code), new ExcelColumn("Tam kod", ExcelColumnKind.Code),
            new ExcelColumn("Birim"), new ExcelColumn("Muhafaza"), new ExcelColumn("Lot no", ExcelColumnKind.Code),
            new ExcelColumn("Belge miktarı", ExcelColumnKind.Number), new ExcelColumn("Sağlam", ExcelColumnKind.Number),
            new ExcelColumn("Hasarlı", ExcelColumnKind.Number));

    public async Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken)
    {
        var list = InventoryExport.Checked(await receipts.LinesAsync(
            context.Id("branchId"), context.Text("state"), context.Id("supplierId"), context.Date("from"), context.Date("to"), context.Id("productId"),
            context.Text("q"), skip, take, cancellationToken));
        return [.. list.Items.Select(l => (IReadOnlyList<object?>)
        [
            l.ReceiptCode, l.BranchCode, l.SupplierName, l.ExternalNo, l.ArrivalDate, l.StateText, l.LineNo, l.InternalCode, l.Designation,
            l.BaseUnit, l.ConditionName, l.LotNo, l.DocumentQuantity, l.CountedSound, l.CountedDamaged,
        ])];
    }
}

/// <summary>Uyuşmazlıklar: one row per discrepancy, with the screen's filters.</summary>
internal sealed class DiscrepancyExportSource(ReceiptService receipts) : IExportSource
{
    public string Key => "uyusmazliklar";

    public string Title => "Uyuşmazlıklar";

    public string ExportPermission => InventoryPermissions.ReceivingExport;

    public string ViewPermission => InventoryPermissions.ReceivingView;

    public int PageSize => ReceiptService.MaxTake;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        ReceiptExport.Columns(
            new ExcelColumn("Mal kabul no", ExcelColumnKind.Code), new ExcelColumn("Lokasyon", ExcelColumnKind.Code), new ExcelColumn("Tedarikçi"),
            new ExcelColumn("Geliş tarihi", ExcelColumnKind.Date), new ExcelColumn("İç kod", ExcelColumnKind.Code), new ExcelColumn("Tam kod", ExcelColumnKind.Code),
            new ExcelColumn("Tür"), new ExcelColumn("Miktar", ExcelColumnKind.Number), new ExcelColumn("Durum"),
            new ExcelColumn("Karar", ExcelColumnKind.Date), new ExcelColumn("Karar veren"), new ExcelColumn("İade", ExcelColumnKind.Date),
            new ExcelColumn("Not"));

    public async Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken)
    {
        var list = InventoryExport.Checked(await receipts.DiscrepanciesAsync(
            context.Id("branchId"), context.Text("state"), context.Enum<DiscrepancyType>("type"), context.Id("supplierId"), context.Date("from"),
            context.Date("to"), context.Id("productId"), skip, take, cancellationToken));
        return [.. list.Items.Select(d => (IReadOnlyList<object?>)
        [
            d.ReceiptCode, d.BranchCode, d.SupplierName, d.ArrivalDate, d.InternalCode, d.Designation, d.TypeName, d.Quantity, d.StatusName,
            d.DecidedAt, d.DecidedByName, d.ReturnedAt, d.Note,
        ])];
    }
}
