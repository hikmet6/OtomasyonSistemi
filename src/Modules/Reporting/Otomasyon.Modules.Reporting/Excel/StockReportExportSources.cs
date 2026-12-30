using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Idle;
using Otomasyon.Modules.Reporting.Packaging;
using Otomasyon.Modules.Reporting.Reservations;

namespace Otomasyon.Modules.Reporting.Excel;

/// <summary>
/// Hareketsiz Stok (T2-11): one row per card, as on the screen. No price and no cost column, whoever asks. The cards are looked
/// for once, with the first page, and only the rows are read page by page: all in one snapshot, so they fit each other.
/// </summary>
internal sealed class IdleStockExportSource(IdleStockQueries queries, ExportSnapshot snapshot) : IExportSource
{
    private IReadOnlyList<IdleCard>? cards;

    public string Key => "hareketsiz-stok";

    public string Title => "Hareketsiz Stok";

    public string ExportPermission => InventoryPermissions.StockExport;

    public string ViewPermission => InventoryPermissions.StockView;

    public int PageSize => ReportExport.PageSize;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult(ReportExport.Columns(
            new ExcelColumn("İç kod", ExcelColumnKind.Code), new ExcelColumn("Tam kod", ExcelColumnKind.Code), new ExcelColumn("Marka"),
            new ExcelColumn("Miktar", ExcelColumnKind.Number), new ExcelColumn("Birim"), new ExcelColumn("Lokasyonlar", Width: 40),
            new ExcelColumn("En eski giriş", ExcelColumnKind.Date), new ExcelColumn("Son satış / kullanım", ExcelColumnKind.Date),
            new ExcelColumn("Gün", ExcelColumnKind.Integer)));

    public Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken) =>
        snapshot.ReadAsync(take, async () =>
        {
            var filter = IdleFilter.Read(ReportExport.Query(context));
            cards ??= await queries.CardsAsync(filter, cancellationToken);
            await ReportExport.RefuseWhenTooManyAsync(skip, () => Task.FromResult(cards.Count > ExcelLimits.MaxRows));
            return [.. (await queries.RowsAsync(filter, [.. cards.Skip(skip).Take(take)], cancellationToken)).Select(i => (IReadOnlyList<object?>)
            [
                i.InternalCode, i.Designation, i.BrandName, i.Quantity, i.BaseUnit,
                string.Join(" · ", i.ByBranch.Select(b => $"{b.BranchCode} {MovementTexts.Number(b.Quantity)}")),
                i.OldestReceipt, i.LastDemandAt, i.IdleDays,
            ])];
        }, cancellationToken);
}

/// <summary>Açık / Eski Muhafazalı (T2-11): one row per balance. The title has no slash: it is the file's name too.</summary>
internal sealed class OpenPackagingExportSource(OpenPackagingQueries queries, ExportSnapshot snapshot) : IExportSource
{
    public string Key => "acik-muhafaza";

    public string Title => "Açık - Eski Muhafazalı";

    public string ExportPermission => InventoryPermissions.StockExport;

    public string ViewPermission => InventoryPermissions.StockView;

    public int PageSize => ReportExport.PageSize;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult(ReportExport.Columns(
            new ExcelColumn("İç kod", ExcelColumnKind.Code), new ExcelColumn("Tam kod", ExcelColumnKind.Code), new ExcelColumn("Marka"),
            new ExcelColumn("Lokasyon", ExcelColumnKind.Code), new ExcelColumn("Yer", ExcelColumnKind.Code), new ExcelColumn("Muhafaza"),
            new ExcelColumn("Giriş tarihi", ExcelColumnKind.Date), new ExcelColumn("Gün", ExcelColumnKind.Integer), new ExcelColumn("Lot", ExcelColumnKind.Code),
            new ExcelColumn("Miktar", ExcelColumnKind.Number), new ExcelColumn("Birim")));

    public Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken) =>
        snapshot.ReadAsync(take, async () =>
        {
            var filter = PackagingFilter.Read(ReportExport.Query(context));
            await ReportExport.RefuseWhenTooManyAsync(skip, () => queries.ExceedsAsync(filter, ExcelLimits.MaxRows, cancellationToken));
            var page = await queries.ListAsync(filter, skip, take, counted: false, cancellationToken);
            return [.. page.Items.Select(i => (IReadOnlyList<object?>)
            [
                i.InternalCode, i.Designation, i.BrandName, i.BranchCode, i.Place, i.Condition, i.ReceiptDate, i.AgeDays, i.LotNo, i.Quantity, i.BaseUnit,
            ])];
        }, cancellationToken);
}

/// <summary>Süresi Dolan Ayırmalar (T2-11): one row per document and card; exported with the orders list's permission.</summary>
internal sealed class ExpiredReservationExportSource(ExpiredReservationQueries queries, ExportSnapshot snapshot) : IExportSource
{
    public string Key => "suresi-dolan-ayirmalar";

    public string Title => "Süresi Dolan Ayırmalar";

    public string ExportPermission => InventoryPermissions.BinsExport;

    public string ViewPermission => InventoryPermissions.ReservationsView;

    public int PageSize => ReportExport.PageSize;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult(ReportExport.Columns(
            new ExcelColumn("Belge", ExcelColumnKind.Code), new ExcelColumn("Lokasyon", ExcelColumnKind.Code), new ExcelColumn("Müşteri"),
            new ExcelColumn("Son gün", ExcelColumnKind.Date), new ExcelColumn("Gecikme (gün)", ExcelColumnKind.Integer),
            new ExcelColumn("İç kod", ExcelColumnKind.Code), new ExcelColumn("Tam kod", ExcelColumnKind.Code), new ExcelColumn("Marka"),
            new ExcelColumn("Miktar", ExcelColumnKind.Number), new ExcelColumn("Birim")));

    public Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken) =>
        snapshot.ReadAsync(take, async () =>
        {
            var filter = ReservationFilter.Read(ReportExport.Query(context));
            await ReportExport.RefuseWhenTooManyAsync(skip, () => queries.ExceedsAsync(filter, ExcelLimits.MaxRows, cancellationToken));
            var page = await queries.ListAsync(filter, skip, take, counted: false, cancellationToken);
            return [.. page.Items.Select(i => (IReadOnlyList<object?>)
            [
                i.Code, i.BranchCode, i.PartyName, i.ExpiresAt, i.DaysOverdue, i.InternalCode, i.Designation, i.BrandName, i.Quantity, i.BaseUnit,
            ])];
        }, cancellationToken);
}
