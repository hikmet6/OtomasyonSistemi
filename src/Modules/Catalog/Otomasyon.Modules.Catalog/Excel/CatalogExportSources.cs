using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Catalog.Belts;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Catalog.Search;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.Modules.Catalog.Excel;

/// <summary>
/// "Excel'e aktar" for the catalog lists (issue 13). Each source reads with its list screen's own query (the endpoints'
/// <c>QueryAsync</c> / <c>*RowsAsync</c>, the same filters as the screen's query string) and writes the columns of the
/// list's import template, so an exported file imports back as "Aynı". The sources that are read page by page read all their
/// pages in one SNAPSHOT transaction (ADR 0013): a card written meanwhile moves no row to another page.
/// </summary>
internal static class CatalogExport
{
    /// <summary>No list cap: the export engine stops at 100,000 rows.</summary>
    public const int All = ExcelLimits.MaxRows + 1;

    /// <summary>The value an endpoint handler answered with (the screen's own list), for the sources that call it.</summary>
    public static T Value<T>(IResult result) => (T)((IValueHttpResult)result).Value!;
}

internal sealed class ProductExportSource(
    CatalogDbContext db, BeltSearch beltSearch, IPartyDirectory parties, SnapshotReads<CatalogDbContext> snapshot) : IExportSource
{
    // Read once per export, not once per page (a source lives for one request; fix round, platform N6).
    private CatalogNames? loadedNames;

    public string Key => "urun-kartlari";

    public string Title => "Ürün kartları";

    public string ExportPermission => CatalogPermissions.ProductsExport;

    public string ViewPermission => CatalogPermissions.ProductsView;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>([.. ProductImportTemplate.AllColumns.Select(c =>
            new ExportColumn(c, c.Header is ProductImportTemplate.PriceColumn or ProductImportTemplate.CurrencyColumn ? CatalogPermissions.PriceView : null))]);

    public Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken) =>
        snapshot.PageAsync(take, () => RowsAsync(context, skip, take, cancellationToken), cancellationToken);

    private async Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken)
    {
        var query = await ProductEndpoints.QueryAsync(
            context.Text("q"), context.Id("categoryId"), context.Id("brandId"), context.Id("baseCodeId"), context.Enum<ParseStatus>("parseStatus"),
            db, beltSearch, cancellationToken);
        if (query is null)
        {
            return [];
        }

        var page = await query.Skip(skip).Take(take).ToListAsync(cancellationToken);
        var names = loadedNames ??= await CatalogNames.LoadAsync(db, cancellationToken);
        var supplierIds = page.Where(p => p.PreferredSupplierId is not null).Select(p => p.PreferredSupplierId!.Value).Distinct().ToList();
        var suppliers = supplierIds.Count == 0 ? new Dictionary<Guid, PartyReference>() : await parties.FindManyAsync(supplierIds, cancellationToken);
        return [.. page.Select(p => (IReadOnlyList<object?>)
        [
            names.BrandNamesById.GetValueOrDefault(p.BrandId),
            names.CategoryText(p.CategoryId),
            p.Designation,
            p.Name,
            names.UnitNamesById.GetValueOrDefault(p.UnitId),
            p.TrackingType switch { TrackingType.Lot => "Lot", TrackingType.Serial => "Seri", _ => "Yok" },
            string.Join(";", p.Barcodes.Select(b => b.Barcode).Order(StringComparer.Ordinal)),
            string.Join(";", p.AltCodes.OrderBy(a => a.Kind).ThenBy(a => a.Code, StringComparer.Ordinal).Select(a => a.Code)),
            p.PreferredSupplierId is { } supplier ? suppliers.GetValueOrDefault(supplier)?.Code : null,
            p.ListPrice,
            p.ListPrice is null ? null : p.Currency,
            p.Note,
            p.IsActive,
            p.InternalCode,
        ])];
    }
}

/// <summary>Min/maks: one row per card and location level, for the cards the card list's filters find.</summary>
internal sealed class MinMaxExportSource(
    CatalogDbContext db, BeltSearch beltSearch, IBranchDirectory branches, SnapshotReads<CatalogDbContext> snapshot) : IExportSource
{
    // Read once per export, not once per page (a source lives for one request; fix round, platform N6).
    private CatalogNames? loadedNames;

    private Dictionary<Guid, string>? branchCodes;

    public string Key => "min-maks";

    public string Title => "Min-maks";

    public string ExportPermission => CatalogPermissions.ProductsExport;

    public string ViewPermission => CatalogPermissions.ProductsView;

    public Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>([.. new MinMaxImportTemplate(db, null!, branches).Columns.Select(c => new ExportColumn(c))]);

    public Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken) =>
        snapshot.PageAsync(take, () => RowsAsync(context, skip, take, cancellationToken), cancellationToken);

    private async Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken)
    {
        var query = await ProductEndpoints.QueryAsync(
            context.Text("q"), context.Id("categoryId"), context.Id("brandId"), context.Id("baseCodeId"), context.Enum<ParseStatus>("parseStatus"),
            db, beltSearch, cancellationToken);
        if (query is null)
        {
            return [];
        }

        var levels = await query
            .SelectMany(p => p.LocationLevels.Select(l => new { p.InternalCode, p.BrandId, p.Designation, l.BranchId, l.Min, l.Max }))
            .OrderBy(l => l.InternalCode).ThenBy(l => l.BranchId)
            .Skip(skip).Take(take).ToListAsync(cancellationToken);
        var names = loadedNames ??= await CatalogNames.LoadAsync(db, cancellationToken);
        var codes = branchCodes ??= (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);
        return [.. levels.Select(l => (IReadOnlyList<object?>)
            [l.InternalCode, names.BrandNamesById.GetValueOrDefault(l.BrandId), l.Designation, codes.GetValueOrDefault(l.BranchId), l.Min, l.Max])];
    }
}

/// <summary>Ana kodlar: with a category (<c>categoryId</c>) the attribute columns of that category's template follow.</summary>
internal sealed class BaseCodeExportSource(
    CatalogDbContext db, BeltSearch beltSearch, SnapshotReads<CatalogDbContext> snapshot) : IExportSource
{
    // Read once per export, not once per page (a source lives for one request; fix round, platform N6).
    private CatalogNames? loadedNames;

    public string Key => "ana-kodlar";

    public string Title => "Ana kodlar";

    public string ExportPermission => CatalogPermissions.ProductsExport;

    public string ViewPermission => CatalogPermissions.ProductsView;

    public async Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        [.. (await AttributesAsync(context, cancellationToken)).Columns.Select(c => new ExportColumn(c))];

    public Task<IReadOnlyList<IReadOnlyList<object?>>> ReadPageAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken) =>
        snapshot.PageAsync(take, () => RowsAsync(context, skip, take, cancellationToken), cancellationToken);

    private async Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, int skip, int take, CancellationToken cancellationToken)
    {
        var (query, problem) = await BaseCodeEndpoints.QueryAsync(
            context.Text("q"), context.Id("categoryId"), context.Id("attributeId"), context.Number("min"), context.Number("max"), db, beltSearch, cancellationToken);
        if (query is null)
        {
            throw ExportContext.Refused(problem!.Value.Field, problem.Value.Message);
        }

        var page = await query.Skip(skip).Take(take).ToListAsync(cancellationToken);
        var names = loadedNames ??= await CatalogNames.LoadAsync(db, cancellationToken);
        var (_, attributes) = await AttributesAsync(context, cancellationToken);
        return [.. page.Select(b =>
        {
            var values = b.Values.ToDictionary(v => v.AttributeId);
            var row = new List<object?> { names.CategoryText(b.CategoryId), b.Code };
            row.AddRange(attributes.Select(a => values.TryGetValue(a.Id, out var v) ? (object?)v.NumberValue ?? v.TextValue : null));
            return (IReadOnlyList<object?>)row;
        })];
    }

    private async Task<(IReadOnlyList<ExcelColumn> Columns, IReadOnlyList<AttributeDefinition> Attributes)> AttributesAsync(
        ExportContext context, CancellationToken cancellationToken)
    {
        var template = new BaseCodeImportTemplate(db, null!, null!);
        if (context.Id("categoryId") is not { } id
            || await db.Categories.AsNoTracking().Include(c => c.Attributes).SingleOrDefaultAsync(c => c.Id == id, cancellationToken) is not { } category)
        {
            return (template.Columns, []);
        }

        var columns = await template.ColumnsAsync(context.Parameters, cancellationToken);
        return (columns, category.CodeScheme == CodeScheme.Belt ? [] : [.. category.Attributes.OrderBy(a => a.SortOrder)]);
    }
}

internal sealed class CategoryExportSource(CatalogDbContext db) : ListExportSource
{
    public override string Key => "kategoriler";

    public override string Title => "Kategoriler";

    public override string ExportPermission => CatalogPermissions.DefinitionsExport;

    public override string ViewPermission => CatalogPermissions.ProductsView;

    public override Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(
        [
            new ExcelColumn("Ad"), new ExcelColumn("Kod öneki", ExcelColumnKind.Code), new ExcelColumn("Üst kategori"), new ExcelColumn("Kod şeması"),
            new ExcelColumn("Eşdeğerlik"), new ExcelColumn("Muhafaza takibi", ExcelColumnKind.Boolean), new ExcelColumn("Hedef ay", ExcelColumnKind.Integer),
            new ExcelColumn("Lot no", ExcelColumnKind.Boolean), new ExcelColumn("Özellikler"),
        ]);

    protected override async Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken)
    {
        var list = CatalogExport.Value<List<CategorySummary>>(await CategoryEndpoints.ListAsync(context.Text("q"), db, cancellationToken));
        var all = (await db.Categories.AsNoTracking().Select(c => new { c.Id, c.Name }).ToListAsync(cancellationToken)).ToDictionary(c => c.Id, c => c.Name);
        return [.. list.Select(c => (IReadOnlyList<object?>)
        [
            c.Name, c.CodePrefix, c.ParentId is { } parent ? all.GetValueOrDefault(parent) : null,
            c.CodeScheme == CodeScheme.Belt ? "Kayış" : "Standart",
            c.EquivalenceMode == EquivalenceMode.Manual ? "Elle" : "Otomatik",
            c.TracksStorageCondition, c.TargetMonths, c.AllowsLotNumber,
            string.Join(";", c.Attributes.Select(a => a.Unit is { Length: > 0 } unit ? $"{a.Name} ({unit})" : a.Name)),
        ])];
    }
}

internal sealed class BrandExportSource(CatalogDbContext db) : ListExportSource
{
    public override string Key => "markalar";

    public override string Title => "Markalar";

    public override string ExportPermission => CatalogPermissions.DefinitionsExport;

    public override string ViewPermission => CatalogPermissions.ProductsView;

    public override Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>([new ExcelColumn("Ad"), new ExcelColumn("Aktif", ExcelColumnKind.Boolean)]);

    protected override async Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken) =>
        [.. CatalogExport.Value<List<BrandSummary>>(await DefinitionEndpoints.ListBrandsAsync(context.Text("q"), db, cancellationToken))
            .Select(b => (IReadOnlyList<object?>)[b.Name, b.IsActive])];
}

internal sealed class UnitExportSource(CatalogDbContext db) : ListExportSource
{
    public override string Key => "birimler";

    public override string Title => "Birimler";

    public override string ExportPermission => CatalogPermissions.DefinitionsExport;

    public override string ViewPermission => CatalogPermissions.ProductsView;

    public override Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>([new ExcelColumn("Ad"), new ExcelColumn("Kısaltma"), new ExcelColumn("Kesirli", ExcelColumnKind.Boolean)]);

    protected override async Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken) =>
        [.. CatalogExport.Value<List<UnitSummary>>(await DefinitionEndpoints.ListUnitsAsync(context.Text("q"), db, cancellationToken))
            .Select(u => (IReadOnlyList<object?>)[u.Name, u.Symbol, u.AllowsFraction])];
}

internal sealed class BeltProfileExportSource(CatalogDbContext db) : ListExportSource
{
    public override string Key => "kayis-profilleri";

    public override string Title => "Kayış profilleri";

    public override string ExportPermission => CatalogPermissions.DefinitionsExport;

    public override string ViewPermission => CatalogPermissions.ProductsView;

    public override Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>([.. BeltProfileImportTemplate.AllColumns.Select(c => new ExportColumn(c))]);

    protected override async Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken)
    {
        var profiles = await BeltProfileEndpoints.ListQuery(db).ToListAsync(cancellationToken);
        var codes = profiles.ToDictionary(p => p.Id, p => p.Code);
        var pairs = await db.BeltProfileEquivalences.AsNoTracking().Select(e => new { e.ProfileAId, e.ProfileBId }).ToListAsync(cancellationToken);
        return [.. profiles.Select(p => BeltProfileImportTemplate.Row(p, pairs
            .Where(e => e.ProfileAId == p.Id || e.ProfileBId == p.Id)
            .Select(e => codes.GetValueOrDefault(e.ProfileAId == p.Id ? e.ProfileBId : e.ProfileAId) ?? string.Empty)
            .Where(c => c.Length > 0)
            .Order(StringComparer.Ordinal)))];
    }
}

internal sealed class AffixExportSource(CatalogDbContext db) : ListExportSource
{
    public override string Key => "ek-kod-sozlugu";

    public override string Title => "Ek kod sözlüğü";

    public override string ExportPermission => CatalogPermissions.EquivalenceExport;

    public override string ViewPermission => CatalogPermissions.EquivalenceView;

    public override Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>([.. new AffixImportTemplate(db, null!, null!).Columns.Select(c => new ExportColumn(c))]);

    protected override async Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken)
    {
        var list = await AffixEndpoints.ListRowsAsync(
            context.Text("q"), context.Id("categoryId"), context.Enum<AffixPosition>("position"), context.Id("brandId"), context.Flag("isActive"),
            context.Text("classCode"), db, CatalogExport.All, cancellationToken);
        var names = await CatalogNames.LoadAsync(db, cancellationToken);
        return [.. list.Select(a => (IReadOnlyList<object?>)
        [
            names.CategoryText(a.CategoryId) ?? a.CategoryName, EquivalenceImport.PositionText(a.Position), a.Token, a.BrandName, string.Join(";", a.Classes),
            EquivalenceImport.EffectText(a.Effect), a.Description, a.IsActive, a.Source == AffixSource.Excel ? "Excel" : "Elle", null,
        ])];
    }
}

internal sealed class ClassRelationExportSource(CatalogDbContext db) : ListExportSource
{
    public override string Key => "sinif-iliskileri";

    public override string Title => "Sınıf ilişkileri";

    public override string ExportPermission => CatalogPermissions.EquivalenceExport;

    public override string ViewPermission => CatalogPermissions.EquivalenceView;

    public override Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>([.. new ClassRelationImportTemplate(db, null!, null!).Columns.Select(c => new ExportColumn(c))]);

    protected override async Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken) =>
        [.. (await EquivalenceTableEndpoints.RelationRowsAsync(context.Text("classCode"), db, CatalogExport.All, cancellationToken))
            .Select(r => (IReadOnlyList<object?>)[r.ClassA, r.ClassB, r.Note])];
}

internal sealed class BaseCodeAliasExportSource(CatalogDbContext db) : ListExportSource
{
    public override string Key => "ana-kod-esleri";

    public override string Title => "Ana kod eşleri";

    public override string ExportPermission => CatalogPermissions.EquivalenceExport;

    public override string ViewPermission => CatalogPermissions.EquivalenceView;

    public override Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>([.. new BaseCodeAliasImportTemplate(db, null!, null!, null!).Columns.Select(c => new ExportColumn(c))]);

    protected override async Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken)
    {
        var names = await CatalogNames.LoadAsync(db, cancellationToken);
        return
        [.. (await EquivalenceTableEndpoints.AliasRowsAsync(context.Id("categoryId"), context.Text("q"), context.Enum<BaseCodeAliasKind>("kind"), db, CatalogExport.All, cancellationToken))
            .Select(a => (IReadOnlyList<object?>)[names.CategoryText(a.CategoryId) ?? a.CategoryName, a.FromCode, a.ToCode, EquivalenceImport.AliasKindText(a.Kind), a.Note])];
    }
}

internal sealed class EquivalenceOverrideExportSource(CatalogDbContext db) : ListExportSource
{
    public override string Key => "kart-istisnalari";

    public override string Title => "Kart istisnaları";

    public override string ExportPermission => CatalogPermissions.EquivalenceExceptionsExport;

    public override string ViewPermission => CatalogPermissions.EquivalenceView;

    public override Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>([.. new EquivalenceOverrideImportTemplate(db, null!, null!, null!).Columns.Select(c => new ExportColumn(c))]);

    protected override async Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken)
    {
        var list = await EquivalenceExceptionEndpoints.OverrideRowsAsync(context.Id("productId"), db, CatalogExport.All, cancellationToken);
        var names = await CatalogNames.LoadAsync(db, cancellationToken);
        return [.. list.Select(o => (IReadOnlyList<object?>)
        [
            o.ProductA.InternalCode, names.BrandNamesById.GetValueOrDefault(o.ProductA.BrandId), o.ProductA.Designation,
            o.ProductB.InternalCode, names.BrandNamesById.GetValueOrDefault(o.ProductB.BrandId), o.ProductB.Designation,
            EquivalenceOverrideImportTemplate.KindText(o.Kind), o.Note,
        ])];
    }
}

/// <summary>Eşdeğer grupları with their members: one row per membership (a group without members is one row, member blank).</summary>
internal sealed class EquivalenceGroupExportSource(CatalogDbContext db) : ListExportSource
{
    public override string Key => "esdeger-gruplari";

    public override string Title => "Eşdeğer grupları";

    public override string ExportPermission => CatalogPermissions.EquivalenceExceptionsExport;

    public override string ViewPermission => CatalogPermissions.EquivalenceView;

    public override Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>([.. new EquivalenceGroupImportTemplate(db, null!, null!, null!).Columns.Select(c => new ExportColumn(c))]);

    protected override async Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken)
    {
        var groups = await EquivalenceExceptionEndpoints.GroupRowsAsync(context.Text("q"), db, CatalogExport.All, cancellationToken);
        var ids = groups.Select(g => g.Id).ToList();
        var members = (await db.Products.AsNoTracking().Where(p => p.EquivalenceGroupId != null && ids.Contains(p.EquivalenceGroupId.Value))
            .Select(p => new { GroupId = p.EquivalenceGroupId!.Value, p.InternalCode }).ToListAsync(cancellationToken))
            .ToLookup(m => m.GroupId, m => m.InternalCode);
        var rows = new List<IReadOnlyList<object?>>();
        foreach (var group in groups)
        {
            var codes = members[group.Id].Order(StringComparer.Ordinal).ToList();
            if (codes.Count == 0)
            {
                rows.Add([group.Name, null, group.Note]);
            }

            rows.AddRange(codes.Select((code, i) => (IReadOnlyList<object?>)[group.Name, code, i == 0 ? group.Note : null]));
        }

        return rows;
    }
}

/// <summary>Tanımsız Ekler: the screen's queue (export only; no import template).</summary>
internal sealed class UndefinedAffixExportSource(CatalogDbContext db) : ListExportSource
{
    public override string Key => "tanimsiz-ekler";

    public override string Title => "Tanımsız ekler";

    public override string ExportPermission => CatalogPermissions.EquivalenceExport;

    public override string ViewPermission => CatalogPermissions.EquivalenceView;

    public override Task<IReadOnlyList<ExportColumn>> ColumnsAsync(ExportContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportColumn>>(
        [
            new ExcelColumn("Jeton", ExcelColumnKind.Code), new ExcelColumn("Konum"), new ExcelColumn("Ana kategori"), new ExcelColumn("Kategori"),
            new ExcelColumn("Kart sayısı", ExcelColumnKind.Integer), new ExcelColumn("Örnekler"), new ExcelColumn("Markalar"),
        ]);

    protected override async Task<IReadOnlyList<IReadOnlyList<object?>>> RowsAsync(ExportContext context, CancellationToken cancellationToken) =>
        [.. (await EquivalenceQueryEndpoints.UndefinedRowsAsync(context.Id("rootCategoryId"), context.Text("q"), db, CatalogExport.All, cancellationToken))
            .Select(u => (IReadOnlyList<object?>)
            [
                u.Token, EquivalenceImport.PositionText(u.Position), u.RootCategoryName, u.CategoryName, u.CardCount,
                string.Join(";", u.Examples), string.Join(";", u.Brands),
            ])];
}
