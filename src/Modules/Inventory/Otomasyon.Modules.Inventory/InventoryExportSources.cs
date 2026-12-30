using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Counts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Inventory;

/// <summary>
/// "Excel'e aktar" for the inventory and location lists (issue 13). Inventory has one export key,
/// <see cref="InventoryPermissions.BinsExport"/>; each list also needs its own view permission. The paged lists read
/// through their screen's service (same filters, same location access) in pages of 200; a refusal of the service is
/// the export's refusal.
/// </summary>
internal static class InventoryExport
{
    public const int ServicePage = 200;

    public static T Value<T>(IResult result) => (T)((IValueHttpResult)result).Value!;

    public static T Checked<T>((T? Value, OperationProblem? Problem) answer)
        where T : class
    {
        Allowed(answer.Problem);
        return answer.Value!;
    }

    /// <summary>A refusal of the service is the export's.</summary>
    public static void Allowed(OperationProblem? refusal)
    {
        if (refusal is { } problem)
        {
            throw new ExportRefusedException(problem.Status, problem.Message, problem.Field ?? "filter");
        }
    }

    public static string StatusText(CountStatus status) => status switch
    {
        CountStatus.Counting => "Sayılıyor",
        CountStatus.PendingApproval => "Onay bekliyor",
        CountStatus.Approved => "Onaylandı",
        _ => status.ToString(),
    };
}

/// <summary>
/// One SNAPSHOT transaction around all the pages of one export (engine review of T2-04, E-2), as the reports' exports read
/// theirs (ADR 0013): a slip or a list written meanwhile moves no row to another page, so none is in the file twice and none
/// is missing. Readers take no locks, so nothing waits for the export; it ends after the last page, or with the request.
/// A screen whose one answer comes from several queries reads them the same way (<see cref="ReadAsync"/>, T2-07).
/// </summary>
internal sealed class InventoryExportSnapshot(SnapshotReads<InventoryDbContext> snapshot)
{
    /// <summary>One page of a source the engine reads page by page.</summary>
    public Task<IReadOnlyList<IReadOnlyList<object?>>> PageAsync(
        int take, Func<Task<IReadOnlyList<IReadOnlyList<object?>>>> read, CancellationToken cancellationToken) => snapshot.PageAsync(take, read, cancellationToken);

    /// <summary>
    /// The rows of a screen that pages documents, when the file has a row for each of their products: every page, until the
    /// documents end or the file would be too long (the engine refuses it then).
    /// </summary>
    public Task<IReadOnlyList<IReadOnlyList<object?>>> EveryPageAsync(
        Func<int, int, Task<(int Documents, IEnumerable<IReadOnlyList<object?>> Rows)>> read, CancellationToken cancellationToken) =>
        snapshot.ReadAsync<IReadOnlyList<IReadOnlyList<object?>>>(async () =>
        {
            var rows = new List<IReadOnlyList<object?>>();
            for (var skip = 0; rows.Count <= ExcelLimits.MaxRows; skip += InventoryExport.ServicePage)
            {
                var (documents, page) = await read(skip, InventoryExport.ServicePage);
                rows.AddRange(page);
                if (documents < InventoryExport.ServicePage)
                {
                    break;
                }
            }

            return rows;
        }, cancellationToken);

    /// <summary>
    /// One answer from several queries: goods that move between two places meanwhile are seen in one of them, never in both or in
    /// neither. Inside an export's snapshot it reads in that one.
    /// </summary>
    public Task<T> ReadAsync<T>(Func<Task<T>> read, CancellationToken cancellationToken) => snapshot.ReadAsync(read, cancellationToken);
}

/// <summary>
/// Raflar: the bin list of one location (<c>branchId</c>) or of every location the user may see, with the import
/// template's columns. Without a <c>kind</c> filter only shelves are written: the areas (GELENLER, …) are opened by the
/// system and the template refuses them, so an exported file imports back unchanged.
/// </summary>
internal sealed class BinExportSource(
    InventoryDbContext db, IBranchDirectory branches, BinAccess access, InventoryExportSnapshot snapshot) : IExportSource
{
    public string Key => "raflar";

    public string Title => "Raflar";

    public string ExportPermission => InventoryPermissions.BinsExport;

    public string ViewPermission => InventoryPermissions.BinsView;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(
        [
            new ExcelColumn(BinImportTemplate.BranchColumn, ExcelColumnKind.Code, Required: true, IsKey: true),
            new ExcelColumn(BinImportTemplate.CodeColumn, ExcelColumnKind.Code, Required: true, IsKey: true),
            new ExcelColumn(BinImportTemplate.NoteColumn),
        ]);

    public Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken) =>
        snapshot.PageAsync(take, () => RowsAsync(context, skip, take, cancellationToken), cancellationToken);

    private async Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken)
    {
        var all = await branches.ListAsync(cancellationToken);
        var wanted = context.Id("branchId");
        if (wanted is { } id && all.All(b => b.Id != id))
        {
            throw new ExportRefusedException(StatusCodes.Status404NotFound, "Lokasyon bulunamadı.");
        }

        var visible = new List<BranchInfo>();
        foreach (var branch in all.Where(b => wanted is null || b.Id == wanted).OrderBy(b => b.Code, StringComparer.Ordinal))
        {
            if (await access.CanViewAsync(branch.Id, cancellationToken))
            {
                visible.Add(branch);
            }
            else if (wanted is not null)
            {
                throw new ExportRefusedException(StatusCodes.Status403Forbidden, ApiProblems.NoBranchAccess);
            }
        }

        var kind = context.Enum<BinKind>("kind") ?? BinKind.Shelf;
        var prefix = context.Text("prefix")?.Trim().ToUpperInvariant();
        if (prefix is not null && (prefix.Length > 10 || !prefix.All(char.IsAsciiLetter)))
        {
            throw ExportContext.Refused("prefix");
        }

        var rows = new List<IReadOnlyList<object?>>();
        var position = 0;
        foreach (var branch in visible)
        {
            var query = BinEndpoints.ListQuery(db, branch.Id, kind, context.Text("q"), context.Flag("isActive"));
            if (prefix is not null)
            {
                // The screen's "Raf harfi": the letters before the first non-letter (A matches A01 and A-01, not AB01).
                query = query.Where(b => b.Code == prefix || EF.Functions.Like(b.Code, prefix + "[^A-Z]%"));
            }

            var count = await query.CountAsync(cancellationToken);
            if (position + count <= skip)
            {
                position += count;
                continue;
            }

            var from = Math.Max(0, skip - position);
            var bins = await query.Skip(from).Take(take - rows.Count).Select(b => new { b.Code, b.Note }).ToListAsync(cancellationToken);
            rows.AddRange(bins.Select(b => (IReadOnlyList<object?>)[branch.Code, b.Code, b.Note]));
            position += count;
            if (rows.Count >= take)
            {
                break;
            }
        }

        return rows;
    }
}

/// <summary>Lokasyonlar: the location list; the IP ranges only for whoever may manage locations, as on the screen.</summary>
internal sealed class BranchExportSource(IBranchDirectory branches) : ListExportSource
{
    public override string Key => "lokasyonlar";

    public override string Title => "Lokasyonlar";

    public override string ExportPermission => InventoryPermissions.BinsExport;

    public override string ViewPermission => OrganizationPermissions.BranchesView;

    public override Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(
        [
            new ExcelColumn("Lokasyon kodu", ExcelColumnKind.Code), new ExcelColumn("Ad"), new ExcelColumn("Tür"),
            new ExcelColumn("Ayrılmış alan", ExcelColumnKind.Boolean),
            new ExportColumn(new ExcelColumn("İzinli IP aralıkları"), OrganizationPermissions.BranchesManage),
        ]);

    protected override async Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken) =>
        [.. (await branches.ListAsync(cancellationToken)).Select(b => (IReadOnlyList<object?>)
        [
            b.Code, b.Name, b.Type == BranchType.Store ? "Mağaza" : "Depo", b.HasReservedArea, string.Join(";", b.AllowedIpRanges),
        ])];
}

internal sealed class OrderExportSource(CustomerOrderService orders, InventoryExportSnapshot snapshot) : IExportSource
{
    public string Key => "siparisler";

    public string Title => "Siparişler ve ayırmalar";

    public string ExportPermission => InventoryPermissions.BinsExport;

    public string ViewPermission => InventoryPermissions.ReservationsView;

    public int PageSize => InventoryExport.ServicePage;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(
        [
            new ExcelColumn("Belge no", ExcelColumnKind.Code), new ExcelColumn("Tür"), new ExcelColumn("Öncelik"), new ExcelColumn("Lokasyon kodu", ExcelColumnKind.Code),
            new ExcelColumn("Cari kodu", ExcelColumnKind.Code), new ExcelColumn("Cari"), new ExcelColumn("Tarih", ExcelColumnKind.Date),
            new ExcelColumn("Son gün", ExcelColumnKind.Date), new ExcelColumn("Teslim tarihi", ExcelColumnKind.Date), new ExcelColumn("Durum"),
            new ExcelColumn("Ürün sayısı", ExcelColumnKind.Integer), new ExcelColumn("Bekleyen ürün", ExcelColumnKind.Integer), new ExcelColumn("Not"),
        ]);

    public async Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken)
    {
        CustomerOrderType? type = Enum.TryParse<CustomerOrderType>(context.Text("type"), ignoreCase: true, out var one) ? one : null;
        if (skip == 0)
        {
            // The states are put right before the first page: the snapshot itself writes nothing, so it can hold nobody up.
            InventoryExport.Allowed(await orders.RepairFilteredAsync(
                context.Id("branchId"), context.Id("partyId"), context.Text("state"), context.Text("q"), type, cancellationToken));
        }

        return await snapshot.PageAsync(take, async () =>
        {
            var list = InventoryExport.Checked(await orders.ListAsync(
                context.Id("branchId"), context.Id("partyId"), context.Text("state"), context.Text("q"), skip, take, cancellationToken, type));
            return [.. list.Items.Select(r => (IReadOnlyList<object?>)
            [
                r.Code, OrderTexts.TypeName(r.Type), OrderTexts.PriorityName(r.Priority), r.BranchCode, r.PartyCode, r.PartyName, r.CreatedAt, r.ExpiresAt, r.DeliveryDate,
                OrderTexts.State(r), r.ProductCount, r.WaitingCount, r.Note,
            ])];
        }, cancellationToken);
    }
}

internal sealed class CountExportSource(CountService counts, InventoryExportSnapshot snapshot) : IExportSource
{
    public string Key => "sayimlar";

    public string Title => "Sayımlar";

    public string ExportPermission => InventoryPermissions.BinsExport;

    public string ViewPermission => InventoryPermissions.CountsView;

    public int PageSize => InventoryExport.ServicePage;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(
        [
            new ExcelColumn("Sayım no", ExcelColumnKind.Code), new ExcelColumn("Lokasyon kodu", ExcelColumnKind.Code),
            new ExcelColumn("Raf kodu", ExcelColumnKind.Code), new ExcelColumn("Durum"), new ExcelColumn("Başlangıç", ExcelColumnKind.Date),
            new ExcelColumn("Sayan"), new ExcelColumn("Satır sayısı", ExcelColumnKind.Integer), new ExcelColumn("24 saatten uzun açık", ExcelColumnKind.Boolean),
            new ExcelColumn("İnceleme", ExcelColumnKind.Date), new ExcelColumn("Not"),
        ]);

    public Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken) =>
        snapshot.PageAsync(take, async () =>
        {
            var list = InventoryExport.Checked(await counts.ListAsync(
                context.Id("branchId"), context.Text("state"), context.Text("q"), context.Id("binId"), skip, take, cancellationToken));
            return [.. list.Items.Select(c => (IReadOnlyList<object?>)
            [
                c.Code, c.BranchCode, c.BinCode, InventoryExport.StatusText(c.Status), c.StartedAt, c.StartedByName, c.LineCount, c.IsStale,
                c.ReviewedAt, c.Note,
            ])];
        }, cancellationToken);
}

/// <summary>Sayım Farkları: the approved differences (issue 12's report), with its own permission.</summary>
internal sealed class CountDifferenceExportSource(CountService counts, InventoryExportSnapshot snapshot) : IExportSource
{
    public string Key => "sayim-farklari";

    public string Title => "Sayım farkları";

    public string ExportPermission => InventoryPermissions.BinsExport;

    public string ViewPermission => InventoryPermissions.CountsDifferences;

    public int PageSize => InventoryExport.ServicePage;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(
        [
            new ExcelColumn("Sayım no", ExcelColumnKind.Code), new ExcelColumn("Onay", ExcelColumnKind.Date),
            new ExcelColumn("Lokasyon kodu", ExcelColumnKind.Code), new ExcelColumn("Raf kodu", ExcelColumnKind.Code),
            new ExcelColumn("İç kod", ExcelColumnKind.Code), new ExcelColumn("Tam kod", ExcelColumnKind.Code), new ExcelColumn("Muhafaza"),
            new ExcelColumn("Birim"), new ExcelColumn("Sistem", ExcelColumnKind.Number), new ExcelColumn("Sayılan", ExcelColumnKind.Number),
            new ExcelColumn("Fark", ExcelColumnKind.Number), new ExcelColumn("Gerekçe"), new ExcelColumn("Onaylayan"),
        ]);

    public Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken) =>
        snapshot.PageAsync(take, async () =>
        {
            var from = context.Date("from");
            var to = context.Date("to");
            var list = InventoryExport.Checked(await counts.DifferencesAsync(
                context.Id("branchId"), from, to, context.Id("productId"), context.Id("binId"), skip, take, cancellationToken));
            return [.. list.Items.Select(d => (IReadOnlyList<object?>)
            [
                d.SessionCode, d.ApprovedAt, d.BranchCode, d.BinCode, d.InternalCode, d.Designation, d.ConditionName, d.BaseUnitName,
                d.System, d.Counted, d.Difference, d.Reason, d.ApprovedByName,
            ])];
        }, cancellationToken);
}

/// <summary>Bulunamayanlar (T2-05, K14): the marks as the report shows them, in one snapshot, with the report's own permission.</summary>
internal sealed class MissingExportSource(CountService counts, InventoryExportSnapshot snapshot) : IExportSource
{
    public string Key => "bulunamayanlar";

    public string Title => "Bulunamayanlar";

    public string ExportPermission => InventoryPermissions.BinsExport;

    public string ViewPermission => InventoryPermissions.CountsDifferences;

    public int PageSize => InventoryExport.ServicePage;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(
        [
            new ExcelColumn("Tarih", ExcelColumnKind.Date), new ExcelColumn("Lokasyon kodu", ExcelColumnKind.Code), new ExcelColumn("Raf kodu", ExcelColumnKind.Code),
            new ExcelColumn("İç kod", ExcelColumnKind.Code), new ExcelColumn("Tam kod", ExcelColumnKind.Code), new ExcelColumn("Marka"), new ExcelColumn("Muhafaza"),
            new ExcelColumn("Birim"), new ExcelColumn("Sonuç"), new ExcelColumn("Eksik", ExcelColumnKind.Number), new ExcelColumn("Toplanan", ExcelColumnKind.Number),
            new ExcelColumn("Sistem", ExcelColumnKind.Number), new ExcelColumn("Belge no", ExcelColumnKind.Code), new ExcelColumn("Liste no", ExcelColumnKind.Code),
            new ExcelColumn("İşaretleyen"), new ExcelColumn("Görev durumu"), new ExcelColumn("Sayım no", ExcelColumnKind.Code),
            new ExcelColumn("Sayımda sayılan", ExcelColumnKind.Number), new ExcelColumn("Sayımda sistem", ExcelColumnKind.Number),
        ]);

    public Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken)
    {
        var (from, to) = (context.Date("from"), context.Date("to"));
        return snapshot.PageAsync(take, async () =>
        {
            var list = InventoryExport.Checked(await counts.MissingAsync(
                context.Id("branchId"), from, to, context.Id("productId"), context.Id("binId"), context.Text("state"), skip, take, cancellationToken));
            return [.. list.Items.Select(m => (IReadOnlyList<object?>)
            [
                m.At, m.BranchCode, m.BinCode, m.InternalCode, m.Designation, m.BrandName, m.ConditionName, m.BaseUnitName, ShelfMissTexts.Name(m.IsShort),
                m.Missing, m.Picked, m.System, m.SourceCode, m.ListCode, m.ByName, ShelfMissTexts.Of(m.State), m.CountCode, m.Counted, m.CountSystem,
            ])];
        }, cancellationToken);
    }
}

internal sealed class StorageConditionExportSource(InventoryDbContext db) : ListExportSource
{
    public override string Key => "muhafaza-durumlari";

    public override string Title => "Muhafaza durumları";

    public override string ExportPermission => InventoryPermissions.BinsExport;

    public override string ViewPermission => InventoryPermissions.StockView;

    public override Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(
        [
            new ExcelColumn("Ad"), new ExcelColumn("Öncelik", ExcelColumnKind.Integer), new ExcelColumn("Varsayılan", ExcelColumnKind.Boolean),
            new ExcelColumn("Belirtilmemiş", ExcelColumnKind.Boolean), new ExcelColumn("Aktif", ExcelColumnKind.Boolean),
        ]);

    protected override async Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken) =>
        [.. InventoryExport.Value<List<StorageConditionInfo>>(await StorageConditionEndpoints.ListAsync(context.Flag("includeInactive"), db, cancellationToken))
            .Select(c => (IReadOnlyList<object?>)[c.Name, c.Priority, c.IsDefault, c.IsUnspecified, c.IsActive])];
}

internal sealed class StockReasonExportSource(InventoryDbContext db) : ListExportSource
{
    public override string Key => "gerekceler";

    public override string Title => "Gerekçeler";

    public override string ExportPermission => InventoryPermissions.BinsExport;

    public override string ViewPermission => InventoryPermissions.StockView;

    public override Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(
        [
            new ExcelColumn("Ad"), new ExcelColumn("Kapsam"), new ExcelColumn("Not zorunlu", ExcelColumnKind.Boolean),
            new ExcelColumn("Sıra", ExcelColumnKind.Integer), new ExcelColumn("Aktif", ExcelColumnKind.Boolean),
        ]);

    protected override async Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken) =>
        [.. InventoryExport.Value<List<StockReasonInfo>>(await StockReasonEndpoints.ListAsync(
                context.Enum<StockReasonScope>("scope"), context.Flag("includeInactive"), db, cancellationToken))
            .Select(r => (IReadOnlyList<object?>)[r.Name, r.Scope.ToString(), r.RequiresNote, r.SortOrder, r.IsActive])];
}
