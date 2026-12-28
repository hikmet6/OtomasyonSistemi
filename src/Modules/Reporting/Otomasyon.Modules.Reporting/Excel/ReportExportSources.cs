using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Modules.Reporting.Movements;
using Otomasyon.Modules.Reporting.Stock;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Reporting.Excel;

/// <summary>
/// "Excel'e aktar" for the reports (issue 15, K11): each file is its screen, read through the same queries with the
/// screen's filters (the query string the screen sends), so location access (K1) and the price rules (K2) are the
/// screen's. Pages of 500, all read in one SNAPSHOT transaction (`ExportSnapshot`); a refusal of the query is the
/// export's refusal. Price and cost columns carry their
/// permission and are left out of the file without it.
/// </summary>
internal static class ReportExport
{
    public const int PageSize = 500;

    /// <summary>The query's refusal as the export's (the same status, message and field).</summary>
    public static async Task<T> CheckedAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return await read();
        }
        catch (ReportRefusedException refused)
        {
            throw new ExportRefusedException(refused.Status, refused.Message, refused.Field);
        }
    }

    public static ReportQuery Query(ExportContext context) => new(context.Parameters);

    /// <summary>
    /// Before the first page: a list over the export cap is refused at once ("Çok fazla satır"), with the engine's message,
    /// instead of after reading 100,000 rows page by page (step 10 measured 47 s for that).
    /// </summary>
    public static async Task RefuseWhenTooManyAsync(int skip, Func<Task<bool>> exceeds)
    {
        if (skip == 0 && await exceeds())
        {
            throw new ExportRefusedException(400, ExportEngine.TooManyRows);
        }
    }

    /// <summary>The time of day of a movement, in Istanbul (the date column carries the day).</summary>
    public static string Time(DateTimeOffset moment) => IstanbulTime.Of(moment).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    public static string? Status(Guid? reversedBy) => reversedBy is null ? null : "Geri alındı";

    public static IReadOnlyList<ExportColumn> Columns(params ExportColumn[] columns) => columns;
}

/// <summary>Hareket Geçmişi, Liste: one row per movement, the latest first.</summary>
internal sealed class MovementExportSource(MovementQueries queries, ExportSnapshot snapshot) : IExportSource
{
    public string Key => "hareketler";

    public string Title => "Hareket geçmişi";

    public string ExportPermission => InventoryPermissions.MovementsExport;

    public string ViewPermission => InventoryPermissions.MovementsView;

    public int PageSize => ReportExport.PageSize;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult(ReportExport.Columns(
            new ExcelColumn("Tarih", ExcelColumnKind.Date), new ExcelColumn("Saat"), new ExcelColumn("Tür"), new ExcelColumn("Belge", ExcelColumnKind.Code),
            new ExcelColumn("Kullanıcı"), new ExcelColumn("Cari kodu", ExcelColumnKind.Code), new ExcelColumn("Cari"),
            new ExcelColumn("Lokasyon", ExcelColumnKind.Code), new ExcelColumn("Varış lokasyonu", ExcelColumnKind.Code),
            new ExcelColumn("Kalem sayısı", ExcelColumnKind.Integer), new ExcelColumn("Ürünler", Width: 60), new ExcelColumn("Gerekçe"), new ExcelColumn("Açıklama"), new ExcelColumn("Durum")));

    public Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken) =>
        snapshot.ReadAsync(take, async () =>
        {
            var filter = MovementFilter.Read(ReportExport.Query(context));
            await ReportExport.RefuseWhenTooManyAsync(skip, () => queries.ExceedsAsync(filter, lines: false, ExcelLimits.MaxRows, cancellationToken));
            var page = await queries.ListAsync(filter, skip, take, counted: false, cancellationToken);
            return [.. page.Items.Select(m => (IReadOnlyList<object?>)
            [
                m.CreatedAt, ReportExport.Time(m.CreatedAt), m.KindName, m.Document, m.UserName, m.PartyCode, m.PartyName, m.BranchCode,
                m.ToBranchCode, m.LineCount, m.Products, m.Reason, m.Note, ReportExport.Status(m.ReversedByMovementId),
            ])];
        }, cancellationToken);
}

/// <summary>Hareket Geçmişi, Ayrıntılı Liste: one row per ledger line, with the price columns of the caller's permissions (K2).</summary>
internal sealed class MovementLineExportSource(MovementQueries queries, ExportSnapshot snapshot) : IExportSource
{
    public string Key => "hareket-satirlari";

    public string Title => "Hareket satırları";

    public string ExportPermission => InventoryPermissions.MovementsExport;

    public string ViewPermission => InventoryPermissions.MovementsView;

    public int PageSize => ReportExport.PageSize;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult(ReportExport.Columns(
            new ExcelColumn("Tarih", ExcelColumnKind.Date), new ExcelColumn("Saat"), new ExcelColumn("Tür"), new ExcelColumn("Belge", ExcelColumnKind.Code),
            new ExcelColumn("Kullanıcı"), new ExcelColumn("Cari kodu", ExcelColumnKind.Code), new ExcelColumn("Cari"),
            new ExcelColumn("Lokasyon", ExcelColumnKind.Code), new ExcelColumn("Varış lokasyonu", ExcelColumnKind.Code), new ExcelColumn("Kalem", ExcelColumnKind.Integer),
            new ExcelColumn("İç kod", ExcelColumnKind.Code), new ExcelColumn("Tam kod", ExcelColumnKind.Code), new ExcelColumn("Marka"),
            new ExcelColumn("Miktar", ExcelColumnKind.Number), new ExcelColumn("Birim"), new ExcelColumn("Girilen"),
            new ExcelColumn("Kaynak", Width: 30), new ExcelColumn("Hedef", Width: 30), new ExcelColumn("Muhafaza"),
            new ExcelColumn("Giriş tarihi", ExcelColumnKind.Date), new ExcelColumn("Lot", ExcelColumnKind.Code), new ExcelColumn("Gerekçe"),
            new ExportColumn(new ExcelColumn("Alış fiyatı", ExcelColumnKind.Number), InventoryPermissions.CostView),
            new ExportColumn(new ExcelColumn("Alış para birimi", ExcelColumnKind.Code), InventoryPermissions.CostView),
            new ExportColumn(new ExcelColumn("Alış kuru", ExcelColumnKind.Number), InventoryPermissions.CostView),
            new ExportColumn(new ExcelColumn("Parti maliyeti", ExcelColumnKind.Number), InventoryPermissions.CostView),
            new ExportColumn(new ExcelColumn("Satış fiyatı", ExcelColumnKind.Number), InventoryPermissions.PriceView),
            new ExportColumn(new ExcelColumn("Satış para birimi", ExcelColumnKind.Code), InventoryPermissions.PriceView),
            new ExportColumn(new ExcelColumn("Satış kuru", ExcelColumnKind.Number), InventoryPermissions.PriceView),
            new ExcelColumn("Durum")));

    public Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken) =>
        snapshot.ReadAsync(take, async () =>
        {
            var filter = MovementFilter.Read(ReportExport.Query(context));
            await ReportExport.RefuseWhenTooManyAsync(skip, () => queries.ExceedsAsync(filter, lines: true, ExcelLimits.MaxRows, cancellationToken));
            var page = await queries.LinesAsync(filter, skip, take, counted: false, cancellationToken);
            return [.. page.Items.Select(l => (IReadOnlyList<object?>)
            [
                l.CreatedAt, ReportExport.Time(l.CreatedAt), l.KindName, l.Document, l.UserName, l.PartyCode, l.PartyName, l.BranchCode, l.ToBranchCode, l.LineNo,
                l.InternalCode, l.Designation, l.BrandName, l.Quantity, l.BaseUnit, l.QuantityText, l.Source, l.Target, l.Condition, l.ReceiptDate, l.LotNo,
                l.Reason,
                l.PurchasePrice?.Amount, l.PurchasePrice?.Currency, l.PurchasePrice?.Rate, l.UnitCost?.Amount,
                l.SalePrice?.Amount, l.SalePrice?.Currency, l.SalePrice?.Rate,
                ReportExport.Status(l.ReversedByMovementId),
            ])];
        }, cancellationToken);
}

/// <summary>Stok Durumu, Liste: one row per card and location, the stock screens' columns (K6).</summary>
internal sealed class StockStatusExportSource(StockStatusQueries queries, ExportSnapshot snapshot) : IExportSource
{
    public string Key => "stok-durumu";

    public string Title => "Stok durumu";

    public string ExportPermission => InventoryPermissions.StockExport;

    public string ViewPermission => InventoryPermissions.StockView;

    public int PageSize => ReportExport.PageSize;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult(ReportExport.Columns(
            new ExcelColumn("İç kod", ExcelColumnKind.Code), new ExcelColumn("Tam kod", ExcelColumnKind.Code), new ExcelColumn("Marka"),
            new ExcelColumn("Kategori"), new ExcelColumn("Birim"), new ExcelColumn("Lokasyon", ExcelColumnKind.Code),
            new ExcelColumn("Raflar", ExcelColumnKind.Number), new ExcelColumn("Gelenler", ExcelColumnKind.Number),
            new ExcelColumn("Satılabilir", ExcelColumnKind.Number), new ExcelColumn("Tahsisli", ExcelColumnKind.Number),
            new ExcelColumn("Gidecekler", ExcelColumnKind.Number),
            new ExcelColumn("Ayrılanlar", ExcelColumnKind.Number), new ExcelColumn("Hasarlı", ExcelColumnKind.Number),
            new ExcelColumn("Yoldaki", ExcelColumnKind.Number), new ExcelColumn("Kontrolde", ExcelColumnKind.Number),
            new ExcelColumn("Muhafaza kırılımı", Width: 40)));

    public Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken) =>
        snapshot.ReadAsync(take, async () =>
        {
            var filter = StockFilter.Read(ReportExport.Query(context));
            await ReportExport.RefuseWhenTooManyAsync(skip, () => queries.ExceedsAsync(filter, grouped: true, ExcelLimits.MaxRows, cancellationToken));
            var page = await queries.StatusAsync(filter, skip, take, counted: false, cancellationToken);
            return [.. page.Items.Select(s => (IReadOnlyList<object?>)
            [
                s.InternalCode, s.Designation, s.BrandName, s.CategoryName, s.BaseUnit, s.BranchCode,
                s.Shelf, s.Incoming, s.Available, s.Allocated, s.Outgoing, s.Reserved, s.Damaged, s.InTransit, s.InControl,
                string.Join(" · ", s.AvailableByCondition.Select(c => $"{c.Name} {MovementTexts.Number(c.Quantity)}")),
            ])];
        }, cancellationToken);
}

/// <summary>Stok Durumu, Ayrıntılı Liste: one row per balance; the batch's purchase cost with <c>Cost.View</c> only (K2).</summary>
internal sealed class StockBalanceExportSource(StockStatusQueries queries, ExportSnapshot snapshot) : IExportSource
{
    public string Key => "stok-bakiyeleri";

    public string Title => "Stok bakiyeleri";

    public string ExportPermission => InventoryPermissions.StockExport;

    public string ViewPermission => InventoryPermissions.StockView;

    public int PageSize => ReportExport.PageSize;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult(ReportExport.Columns(
            new ExcelColumn("İç kod", ExcelColumnKind.Code), new ExcelColumn("Tam kod", ExcelColumnKind.Code), new ExcelColumn("Marka"), new ExcelColumn("Birim"),
            new ExcelColumn("Lokasyon", ExcelColumnKind.Code), new ExcelColumn("Raf", ExcelColumnKind.Code), new ExcelColumn("Muhafaza"),
            new ExcelColumn("Giriş tarihi", ExcelColumnKind.Date), new ExcelColumn("Lot", ExcelColumnKind.Code), new ExcelColumn("Belge", ExcelColumnKind.Code),
            new ExcelColumn("Miktar", ExcelColumnKind.Number),
            new ExportColumn(new ExcelColumn("Alış maliyeti", ExcelColumnKind.Number), InventoryPermissions.CostView),
            new ExportColumn(new ExcelColumn("Maliyet para birimi", ExcelColumnKind.Code), InventoryPermissions.CostView),
            new ExportColumn(new ExcelColumn("Maliyet kuru", ExcelColumnKind.Number), InventoryPermissions.CostView)));

    public Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken) =>
        snapshot.ReadAsync(take, async () =>
        {
            var filter = StockFilter.Read(ReportExport.Query(context));
            await ReportExport.RefuseWhenTooManyAsync(skip, () => queries.ExceedsAsync(filter, grouped: false, ExcelLimits.MaxRows, cancellationToken));
            var page = await queries.BalancesAsync(filter, skip, take, counted: false, cancellationToken);
            return [.. page.Items.Select(b => (IReadOnlyList<object?>)
            [
                b.InternalCode, b.Designation, b.BrandName, b.BaseUnit, b.BranchCode, b.Place, b.Condition, b.ReceiptDate, b.LotNo, b.Document, b.Quantity,
                b.UnitCost?.Amount, b.UnitCost?.Currency, b.UnitCost?.Rate,
            ])];
        }, cancellationToken);
}

/// <summary>Raf İçeriği: what stands in the bins, bin by bin in shelf order; every visible location when the file names none.</summary>
internal sealed class BinContentsExportSource(StockStatusQueries queries, ExportSnapshot snapshot) : IExportSource
{
    public string Key => "raf-icerigi";

    public string Title => "Raf içeriği";

    public string ExportPermission => InventoryPermissions.StockExport;

    public string ViewPermission => InventoryPermissions.StockView;

    public int PageSize => ReportExport.PageSize;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult(ReportExport.Columns(
            new ExcelColumn("Lokasyon", ExcelColumnKind.Code), new ExcelColumn("Raf", ExcelColumnKind.Code), new ExcelColumn("İç kod", ExcelColumnKind.Code),
            new ExcelColumn("Tam kod", ExcelColumnKind.Code), new ExcelColumn("Marka"), new ExcelColumn("Birim"), new ExcelColumn("Muhafaza"),
            new ExcelColumn("Giriş tarihi", ExcelColumnKind.Date), new ExcelColumn("Lot", ExcelColumnKind.Code), new ExcelColumn("Belge", ExcelColumnKind.Code),
            new ExcelColumn("Miktar", ExcelColumnKind.Number)));

    public Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken) =>
        snapshot.ReadAsync(take, async () =>
        {
            var filter = StockFilter.Read(ReportExport.Query(context));
            await ReportExport.RefuseWhenTooManyAsync(skip, () => queries.ExceedsAsync(filter, grouped: false, ExcelLimits.MaxRows, cancellationToken));
            var page = await queries.BinContentsAsync(filter, skip, take, counted: false, cancellationToken);
            return [.. page.Items.Select(b => (IReadOnlyList<object?>)
            [
                b.BranchCode, b.Place, b.InternalCode, b.Designation, b.BrandName, b.BaseUnit, b.Condition, b.ReceiptDate, b.LotNo, b.Document, b.Quantity,
            ])];
        }, cancellationToken);
}
