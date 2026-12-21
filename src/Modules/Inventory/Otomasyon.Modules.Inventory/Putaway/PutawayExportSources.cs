using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Putaway;

/// <summary>
/// "Excel'e aktar" for the putaway lists (K11): the list and the detailed list, read through the screen's own service
/// (same filters: <c>branchId</c>, <c>state</c>, <c>productId</c>, <c>q</c>; same location access). Its own export key,
/// <see cref="PutawayPermissions.Export"/>, next to <see cref="PutawayPermissions.View"/>.
/// </summary>
internal static class PutawayExport
{
    public static string StateText(bool isOpen, PutawayCloseKind? kind) => isOpen
        ? "Açık"
        : kind switch
        {
            PutawayCloseKind.Completed => "Tamamlandı",
            PutawayCloseKind.ByUser => "Kapatıldı",
            PutawayCloseKind.NothingLeft => "Gelenler'de mal kalmadı",
            _ => "Kapalı",
        };
}

/// <summary>Raflama Listeleri: one row per list.</summary>
internal sealed class PutawayListExportSource(PutawayService putaway) : IExportSource
{
    public string Key => "raflama-listeleri";

    public string Title => "Raflama listeleri";

    public string ExportPermission => PutawayPermissions.Export;

    public string ViewPermission => PutawayPermissions.View;

    public int PageSize => InventoryExport.ServicePage;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(
        [
            new ExcelColumn("Liste no", ExcelColumnKind.Code), new ExcelColumn("Lokasyon kodu", ExcelColumnKind.Code),
            new ExcelColumn("Tarih", ExcelColumnKind.Date), new ExcelColumn("Açan"), new ExcelColumn("Durum"),
            new ExcelColumn("Kapanış", ExcelColumnKind.Date), new ExcelColumn("Kapanış gerekçesi"),
            new ExcelColumn("Satır sayısı", ExcelColumnKind.Integer), new ExcelColumn("Planlanan", ExcelColumnKind.Number),
            new ExcelColumn("Raflanan", ExcelColumnKind.Number), new ExcelColumn("Kalan", ExcelColumnKind.Number), new ExcelColumn("Not"),
        ]);

    public async Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken)
    {
        var page = InventoryExport.Checked(await putaway.ListAsync(
            context.Id("branchId"), context.Text("state"), context.Id("productId"), context.Text("q"), skip, take, cancellationToken));
        return [.. page.Items.Select(l => (IReadOnlyList<object?>)
        [
            l.Code, l.BranchCode, l.CreatedAt, l.CreatedByName, PutawayExport.StateText(l.IsOpen, l.CloseKind), l.ClosedAt, l.CloseReason,
            l.LineCount, l.Planned, l.Shelved, l.Remaining, l.Note,
        ])];
    }
}

/// <summary>Raflama Listeleri, Ayrıntılı Liste: one row per list line.</summary>
internal sealed class PutawayLineExportSource(PutawayService putaway) : IExportSource
{
    public string Key => "raflama-satirlari";

    public string Title => "Raflama satırları";

    public string ExportPermission => PutawayPermissions.Export;

    public string ViewPermission => PutawayPermissions.View;

    public int PageSize => InventoryExport.ServicePage;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(
        [
            new ExcelColumn("Liste no", ExcelColumnKind.Code), new ExcelColumn("Lokasyon kodu", ExcelColumnKind.Code),
            new ExcelColumn("Tarih", ExcelColumnKind.Date), new ExcelColumn("Liste açık", ExcelColumnKind.Boolean),
            new ExcelColumn("Ürün kodu", ExcelColumnKind.Code), new ExcelColumn("Tanım"), new ExcelColumn("Muhafaza"),
            new ExcelColumn("Önerilen raf", ExcelColumnKind.Code), new ExcelColumn("Planlanan", ExcelColumnKind.Number),
            new ExcelColumn("Raflanan", ExcelColumnKind.Number), new ExcelColumn("Kalan", ExcelColumnKind.Number),
        ]);

    public async Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken)
    {
        var page = InventoryExport.Checked(await putaway.LinesAsync(
            context.Id("branchId"), context.Text("state"), context.Id("productId"), context.Text("q"), skip, take, cancellationToken));
        return [.. page.Items.Select(l => (IReadOnlyList<object?>)
        [
            l.Code, l.BranchCode, l.CreatedAt, l.IsOpen, l.InternalCode, l.Designation, l.ConditionName, l.SuggestedBinCode,
            l.Planned, l.Shelved, l.Remaining,
        ])];
    }
}
