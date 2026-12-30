using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Sales;

namespace Otomasyon.Modules.Reporting.Excel;

/// <summary>
/// The files of the sales reports (T2-11). The screens put these lists in order in memory, so a file is one read of the
/// whole list, in one snapshot, and not pages of it. A currency nothing was sold in is an empty cell; a price of 0 is a 0.
/// </summary>
internal abstract class SaleExportSource : ListExportSource
{
    public override string ExportPermission => InventoryPermissions.MovementsExport;

    public override string ViewPermission => InventoryPermissions.MovementsView;

    /// <summary>"Tutar (TRY)", "Tutar (USD)", "Tutar (EUR)" and "Fiyatsız satır": in the file only for the holder of the price permission (K2).</summary>
    protected static IEnumerable<ExportColumn> MoneyColumns() =>
        Currencies.All.Select(c => new ExcelColumn($"Tutar ({c})", ExcelColumnKind.Number))
            .Append(new ExcelColumn("Fiyatsız satır", ExcelColumnKind.Integer))
            .Select(c => new ExportColumn(c, InventoryPermissions.PriceView));

    protected static IEnumerable<object?> MoneyCells(SaleMoney? money, int? unpricedLines) =>
        Currencies.All.Select(c => (object?)money?.In(c)).Append(unpricedLines);
}

/// <summary>Müşteri × Ürün and Ürün × Müşteri: one row per customer and card, in the screen's order.</summary>
internal abstract class SalePairExportSource(SaleQueries queries, bool byProduct) : SaleExportSource
{
    public override Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult(ReportExport.Columns(
        [
            new ExcelColumn("Cari kodu", ExcelColumnKind.Code), new ExcelColumn("Cari"),
            new ExcelColumn("İç kod", ExcelColumnKind.Code), new ExcelColumn("Tam kod", ExcelColumnKind.Code), new ExcelColumn("Marka"),
            new ExcelColumn("Miktar", ExcelColumnKind.Number), new ExcelColumn("Birim"),
            new ExcelColumn("Satış sayısı", ExcelColumnKind.Integer), new ExcelColumn("Son satış", ExcelColumnKind.Date),
            .. MoneyColumns(),
        ]));

    protected override Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken) =>
        ReportExport.CheckedAsync<IReadOnlyList<IReadOnlyList<object?>>>(async () =>
            [.. (await queries.PairsAsync(SaleFilter.Read(ReportExport.Query(context)), byProduct, cancellationToken)).Select(p => (IReadOnlyList<object?>)
            [
                p.PartyCode, p.PartyName, p.InternalCode, p.Designation, p.BrandName, p.Quantity, p.BaseUnit, p.SaleCount, p.LastSaleAt,
                .. MoneyCells(p.Money, p.UnpricedLines),
            ])]);
}

internal sealed class CustomerSaleExportSource(SaleQueries queries) : SalePairExportSource(queries, byProduct: false)
{
    public override string Key => "musteri-urun-satislari";

    public override string Title => "Müşteri × Ürün Satışı";
}

internal sealed class ProductSaleExportSource(SaleQueries queries) : SalePairExportSource(queries, byProduct: true)
{
    public override string Key => "urun-musteri-satislari";

    public override string Title => "Ürün × Müşteri Satışı";
}

/// <summary>Eşdeğer Grup Satışı: one row per card of a group; the group's own quantity stands on each of its rows.</summary>
internal sealed class GroupSaleExportSource(SaleQueries queries) : SaleExportSource
{
    public override string Key => "esdeger-satislari";

    public override string Title => "Eşdeğer Grup Satışı";

    public override Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult(ReportExport.Columns(
        [
            new ExcelColumn("Eşdeğer grup"), new ExcelColumn("Ana kategori"), new ExcelColumn("Grup miktarı", ExcelColumnKind.Number), new ExcelColumn("Birim"),
            new ExcelColumn("İç kod", ExcelColumnKind.Code), new ExcelColumn("Tam kod", ExcelColumnKind.Code), new ExcelColumn("Marka"),
            new ExcelColumn("Miktar", ExcelColumnKind.Number),
            .. MoneyColumns(),
        ]));

    protected override Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken) =>
        ReportExport.CheckedAsync<IReadOnlyList<IReadOnlyList<object?>>>(async () =>
            [.. (await queries.GroupsAsync(SaleFilter.ReadGroups(ReportExport.Query(context)), cancellationToken)).SelectMany(g => g.Cards, (g, c) => (IReadOnlyList<object?>)
            [
                g.Label, g.RootCategoryName, g.Quantity, g.BaseUnit, c.InternalCode, c.Designation, c.BrandName, c.Quantity,
                .. MoneyCells(c.Money, c.UnpricedLines),
            ])]);
}
