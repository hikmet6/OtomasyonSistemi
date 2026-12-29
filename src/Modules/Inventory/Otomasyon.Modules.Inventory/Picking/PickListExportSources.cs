using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;

namespace Otomasyon.Modules.Inventory.Picking;

/// <summary>
/// "Excel'e aktar" for the pick lists (T2-04, K24): the list (one row per list) and the detailed list, read through the
/// screen's own service (same filters: <c>branchId</c>, <c>state</c>, <c>orderId</c>, <c>q</c>; same location access).
/// </summary>
internal sealed class PickListExportSource(PickListService lists, InventoryExportSnapshot snapshot) : IExportSource
{
    public string Key => "toplama-listeleri";

    public string Title => "Toplama listeleri";

    public string ExportPermission => PickListPermissions.Export;

    public string ViewPermission => PickListPermissions.View;

    public int PageSize => InventoryExport.ServicePage;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(
        [
            new ExcelColumn("Liste no", ExcelColumnKind.Code), new ExcelColumn("Belge no", ExcelColumnKind.Code), new ExcelColumn("Kime"),
            new ExcelColumn("Lokasyon kodu", ExcelColumnKind.Code), new ExcelColumn("Öncelik"), new ExcelColumn("Teslim tarihi", ExcelColumnKind.Date),
            new ExcelColumn("Tarih", ExcelColumnKind.Date), new ExcelColumn("Açan"), new ExcelColumn("Durum"),
            new ExcelColumn("Kapanış", ExcelColumnKind.Date), new ExcelColumn("Kapanış gerekçesi"),
            new ExcelColumn("Satır sayısı", ExcelColumnKind.Integer), new ExcelColumn("Planlanan", ExcelColumnKind.Number),
            new ExcelColumn("Toplanan", ExcelColumnKind.Number), new ExcelColumn("Kalan", ExcelColumnKind.Number), new ExcelColumn("Not"),
        ]);

    public async Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken)
    {
        await RepairAsync(lists, context, skip, take, cancellationToken);
        return await snapshot.PageAsync(take, async () =>
        {
            var page = InventoryExport.Checked(await lists.ListAsync(Filter(context, skip, take), cancellationToken));
            return [.. page.Items.Select(l => (IReadOnlyList<object?>)
            [
                l.Code, l.SourceCode, l.PartyName, l.BranchCode, OrderTexts.PriorityName(l.Priority), l.DeliveryDate, l.CreatedAt, l.CreatedByName,
                PickStateTexts.Of(l.IsOpen, l.CloseKind), l.ClosedAt, l.CloseReason, l.LineCount, l.Planned, l.Picked, l.Remaining, l.Note,
            ])];
        }, cancellationToken);
    }

    /// <summary>The states are put right before the first page: the snapshot itself writes nothing, so it can hold nobody up.</summary>
    internal static async Task RepairAsync(PickListService lists, ExportContext context, int skip, int take, CancellationToken cancellationToken)
    {
        if (skip == 0 && await lists.RepairFilteredAsync(Filter(context, skip, take), cancellationToken) is { } problem)
        {
            throw new ExportRefusedException(problem.Status, problem.Message, problem.Field ?? "filter");
        }
    }

    internal static PickListService.Filter Filter(ExportContext context, int skip, int take) =>
        new(context.Id("branchId"), context.Text("state"), context.Id("orderId"), context.Text("q"), skip, take);
}

/// <summary>Toplama Listeleri, Ayrıntılı Liste: one row per list line.</summary>
internal sealed class PickListLineExportSource(PickListService lists, InventoryExportSnapshot snapshot) : IExportSource
{
    public string Key => "toplama-satirlari";

    public string Title => "Toplama satırları";

    public string ExportPermission => PickListPermissions.Export;

    public string ViewPermission => PickListPermissions.View;

    public int PageSize => InventoryExport.ServicePage;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(
        [
            new ExcelColumn("Liste no", ExcelColumnKind.Code), new ExcelColumn("Belge no", ExcelColumnKind.Code), new ExcelColumn("Kime"),
            new ExcelColumn("Lokasyon kodu", ExcelColumnKind.Code), new ExcelColumn("Tarih", ExcelColumnKind.Date), new ExcelColumn("Durum"),
            new ExcelColumn("Ürün kodu", ExcelColumnKind.Code), new ExcelColumn("Tanım"), new ExcelColumn("Muhafaza"),
            new ExcelColumn("Önerilen raf", ExcelColumnKind.Code), new ExcelColumn("Planlanan", ExcelColumnKind.Number),
            new ExcelColumn("Toplanan", ExcelColumnKind.Number), new ExcelColumn("Kalan", ExcelColumnKind.Number),
        ]);

    public async Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken)
    {
        await PickListExportSource.RepairAsync(lists, context, skip, take, cancellationToken);
        return await snapshot.PageAsync(take, async () =>
        {
            var page = InventoryExport.Checked(await lists.LinesAsync(PickListExportSource.Filter(context, skip, take), cancellationToken));
            return [.. page.Items.Select(l => (IReadOnlyList<object?>)
            [
                l.Code, l.SourceCode, l.PartyName, l.BranchCode, l.CreatedAt, PickStateTexts.Of(l.IsOpen, l.CloseKind), l.InternalCode, l.Designation,
                l.ConditionName, l.SuggestedBinCode, l.Planned, l.Picked, l.Remaining,
            ])];
        }, cancellationToken);
    }
}

/// <summary>
/// Gidecekler (T2-04, K24): a row for each product a document waits with, with the screen's filters (<c>branchId</c>,
/// <c>partyId</c>, <c>includeReserved</c>, <c>q</c>). The screen pages documents, so the rows are read whole.
/// </summary>
internal sealed class OutgoingExportSource(CustomerOrderService orders, InventoryExportSnapshot snapshot) : ListExportSource
{
    public override string Key => "gidecekler";

    public override string Title => "Gidecekler";

    public override string ExportPermission => PickListPermissions.Export;

    public override string ViewPermission => InventoryPermissions.ReservationsView;

    public override Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(
        [
            new ExcelColumn("Belge no", ExcelColumnKind.Code), new ExcelColumn("Tür"), new ExcelColumn("Müşteri"),
            new ExcelColumn("Lokasyon kodu", ExcelColumnKind.Code), new ExcelColumn("Öncelik"), new ExcelColumn("Teslim tarihi", ExcelColumnKind.Date),
            new ExcelColumn("Ürün kodu", ExcelColumnKind.Code), new ExcelColumn("Tanım"), new ExcelColumn("Gidecekler", ExcelColumnKind.Number),
            new ExcelColumn("Ayrılanlar", ExcelColumnKind.Number), new ExcelColumn("Depodan gelen", ExcelColumnKind.Number),
            new ExcelColumn(PutBackTexts.Title, ExcelColumnKind.Number), new ExcelColumn("Birim"),
        ]);

    protected override Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken) =>
        snapshot.EveryPageAsync(async (skip, take) =>
        {
            var page = InventoryExport.Checked(await orders.OutgoingAsync(
                context.Id("branchId"), context.Id("partyId"), context.Flag("includeReserved") ?? false, context.Text("q"), skip, take, cancellationToken));
            return (page.Items.Count, page.Items.SelectMany(o => o.Lines.Select(l => (IReadOnlyList<object?>)
            [
                o.Code, OrderTexts.TypeName(o.Type), o.PartyName, o.BranchCode, OrderTexts.PriorityName(o.Priority), o.DeliveryDate,
                l.InternalCode, l.Designation, l.Outgoing, l.Reserved, l.Coming, l.PutBack, l.BaseUnitName,
            ])));
        }, cancellationToken);
}
