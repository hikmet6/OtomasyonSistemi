using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Counts;

/// <summary>
/// "Excel'e aktar" of a full count (T2-10): a row for each of its places, as the screen shows them; <c>roundId</c> says which one,
/// without it the file has the headings only.
/// </summary>
internal sealed class CountRoundExportSource(CountRoundService rounds, InventoryExportSnapshot snapshot) : ListExportSource
{
    public override string Key => "tam-sayim";

    public override string Title => CountRoundTexts.One;

    public override string ExportPermission => InventoryPermissions.BinsExport;

    public override string ViewPermission => InventoryPermissions.CountsView;

    public override Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(
        [
            new ExcelColumn("Tam sayım no", ExcelColumnKind.Code), new ExcelColumn("Lokasyon kodu", ExcelColumnKind.Code),
            new ExcelColumn("Yer", ExcelColumnKind.Code), new ExcelColumn("Tür"), new ExcelColumn("Durum"), new ExcelColumn("Sayan"),
            new ExcelColumn("Sayım no", ExcelColumnKind.Code),
        ]);

    protected override async Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken) =>
        context.Id("roundId") is not { } id ? [] : await snapshot.ReadAsync<IReadOnlyList<IReadOnlyList<object?>>>(async () =>
        {
            var (round, problem, _) = await rounds.ReadAsync(id, cancellationToken);
            var shown = InventoryExport.Checked((round, problem));
            return [.. shown.Places.Select(p => (IReadOnlyList<object?>)
            [
                shown.Header.Code, shown.Header.BranchCode, p.BinCode, CountRoundTexts.Kind(p.Kind), CountRoundTexts.State(p.State), p.CounterName, p.CountCode,
            ])];
        }, cancellationToken);
}
