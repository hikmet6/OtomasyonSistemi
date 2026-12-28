using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;

namespace Otomasyon.Modules.Inventory.Transfers;

/// <summary>
/// "Excel'e aktar" for the transfers (T2-06, K16): a row for each transfer, read through the screen's own service (same
/// filters: <c>branchId</c>, <c>direction</c>, <c>state</c>, <c>q</c>; same location access).
/// </summary>
internal sealed class TransferExportSource(TransferService transfers, InventoryExportSnapshot snapshot) : IExportSource
{
    public string Key => "transferler";

    public string Title => "Transferler";

    public string ExportPermission => TransferPermissions.Export;

    public string ViewPermission => TransferPermissions.View;

    public int PageSize => InventoryExport.ServicePage;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(
        [
            new ExcelColumn("Transfer no", ExcelColumnKind.Code), new ExcelColumn("Gönderen lokasyon", ExcelColumnKind.Code),
            new ExcelColumn("Teslim alan lokasyon", ExcelColumnKind.Code), new ExcelColumn("Sipariş no", ExcelColumnKind.Code), new ExcelColumn("Durum"),
            new ExcelColumn("Ürün sayısı", ExcelColumnKind.Integer),
            new ExcelColumn("Açılış", ExcelColumnKind.Date), new ExcelColumn("Açan"), new ExcelColumn("Araç çıkışı", ExcelColumnKind.Date),
            new ExcelColumn("Teslim", ExcelColumnKind.Date), new ExcelColumn("Not"),
        ]);

    public Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken) =>
        snapshot.PageAsync(take, async () =>
        {
            var page = InventoryExport.Checked(await transfers.ListAsync(Filter(context, skip, take), cancellationToken));
            return [.. page.Items.Select(t => (IReadOnlyList<object?>)
            [
                t.Code, t.SourceBranchCode, t.TargetBranchCode, t.Order?.Code, StatusText(t.Status), t.LineCount, t.CreatedAt, t.CreatedByName, t.DispatchedAt, t.ReceivedAt, t.Note,
            ])];
        }, cancellationToken);

    internal static TransferService.Filter Filter(ExportContext context, int skip, int take) =>
        new(context.Id("branchId"), context.Text("direction"), context.Text("state"), context.Text("q"), skip, take);

    internal static string StatusText(TransferStatus status) => status switch
    {
        TransferStatus.Preparing => "Hazırlanıyor",
        TransferStatus.OnTheWay => "Yolda",
        TransferStatus.Received => "Teslim alındı",
        TransferStatus.Cancelled => "İptal edildi",
        _ => status.ToString(),
    };
}

/// <summary>
/// The detailed file: a row for each product of a transfer with the figures of the transfer's page. It names no shelf, and
/// what was picked is empty for who does not see the sending location (K15). The screen pages transfers, so the rows are
/// read whole.
/// </summary>
internal sealed class TransferLineExportSource(TransferService transfers, InventoryExportSnapshot snapshot) : ListExportSource
{
    public override string Key => "transfer-satirlari";

    public override string Title => "Transfer satırları";

    public override string ExportPermission => TransferPermissions.Export;

    public override string ViewPermission => TransferPermissions.View;

    public override Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(
        [
            new ExcelColumn("Transfer no", ExcelColumnKind.Code), new ExcelColumn("Gönderen lokasyon", ExcelColumnKind.Code),
            new ExcelColumn("Teslim alan lokasyon", ExcelColumnKind.Code), new ExcelColumn("Sipariş no", ExcelColumnKind.Code), new ExcelColumn("Durum"),
            new ExcelColumn("Açılış", ExcelColumnKind.Date),
            new ExcelColumn("Araç çıkışı", ExcelColumnKind.Date), new ExcelColumn("Teslim", ExcelColumnKind.Date),
            new ExcelColumn("Ürün kodu", ExcelColumnKind.Code), new ExcelColumn("Tanım"), new ExcelColumn("Birim"),
            new ExcelColumn("İstenen", ExcelColumnKind.Number), new ExcelColumn("Toplanan", ExcelColumnKind.Number),
            new ExcelColumn("Gönderilen", ExcelColumnKind.Number), new ExcelColumn("Sonradan eklenen", ExcelColumnKind.Number),
            new ExcelColumn("Teslim alınan", ExcelColumnKind.Number), new ExcelColumn("Gönderende kalan", ExcelColumnKind.Number),
            new ExcelColumn("Kayıp", ExcelColumnKind.Number), new ExcelColumn("Yolda", ExcelColumnKind.Number),
        ]);

    protected override Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken) =>
        snapshot.EveryPageAsync(async (skip, take) =>
        {
            var (page, problem) = await transfers.FileLinesAsync(TransferExportSource.Filter(context, skip, take), cancellationToken);
            if (problem is not null)
            {
                throw new ExportRefusedException(problem.Status, problem.Message, problem.Field ?? "filter");
            }

            return (page!.Value.Transfers, page.Value.Lines.Select(l => (IReadOnlyList<object?>)
            [
                l.Transfer.Code, l.Transfer.SourceBranchCode, l.Transfer.TargetBranchCode, l.Transfer.Order?.Code, TransferExportSource.StatusText(l.Transfer.Status),
                l.Transfer.CreatedAt, l.Transfer.DispatchedAt, l.Transfer.ReceivedAt, l.InternalCode, l.Designation, l.BaseUnitName,
                l.Quantity, l.Picked, l.Sent, l.Added, l.Received, l.Kept, l.Lost, l.OnTheWay,
            ]));
        }, cancellationToken);
}
