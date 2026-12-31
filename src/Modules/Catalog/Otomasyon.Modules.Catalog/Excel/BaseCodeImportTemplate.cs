using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Catalog.Writing;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Excel;

/// <summary>
/// The "Ana kodlar ve ölçüler" Excel template (issue 13), one category at a time (<c>categoryId</c>): the base code and a
/// column per attribute of the category's template. Natural key (category, canonical code); in a belt category the code
/// is read as a belt and its sizes come from it (no attribute columns). An update writes the filled attribute cells;
/// the base code itself is never renamed here. Rules are <see cref="BaseCodeWriter"/>'s.
/// </summary>
internal sealed class BaseCodeImportTemplate(CatalogDbContext db, BaseCodeWriter writer, ICatalogChangeFeed feed) : IImportTemplate
{
    public const string ParameterName = "categoryId";
    public const string CategoryColumn = "Kategori";
    public const string CodeColumn = "Ana kod";

    private static readonly IReadOnlyList<ExcelColumn> BaseColumns =
    [
        new(CategoryColumn, Description: "Bilgi amaçlı: şablonun kategorisi. Başka bir kategori yazılırsa satır hatalıdır.", Example: ""),
        new(CodeColumn, ExcelColumnKind.Code, Required: true, IsKey: true, Description: "Ana kod (ör. 6204). Kayış kategorisinde kayış kodu (SPC 5300 Lw).", Example: "6204"),
    ];

    private Category? category;
    private Dictionary<string, Guid>? known;

    public string Key => "ana-kodlar";

    public string Title => "Ana kodlar ve ölçüler";

    public IReadOnlyList<ExcelColumn> Columns => BaseColumns;

    public string ImportPermission => CatalogPermissions.ProductsImport;

    public string? ExportPermission => CatalogPermissions.ProductsExport;

    public string? ExportKey => "ana-kodlar";

    public string? Parameter => ParameterName;

    public IReadOnlyList<string> GuideNotes { get; } =
    [
        "Şablon bir kategori içindir; sütunlar o kategorinin özellik şablonundan gelir.",
        "Güncellemede yalnız dolu özellik hücreleri yazılır; ana kodun kendisi değişmez.",
        "Kayış kategorisinde ölçüler koddan okunur; özellik sütunu yoktur.",
    ];

    public async Task<IReadOnlyList<ExcelColumn>> ColumnsAsync(IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken) =>
        ColumnsFor(await CategoryAsync(parameters, cancellationToken));

    /// <summary>The template's columns for a category, which the list's export writes too; the base ones alone without a category.</summary>
    public static IReadOnlyList<ExcelColumn> ColumnsFor(Category? category) =>
        category is null ? BaseColumns : [.. BaseColumns, .. AttributesOf(category).Select(a => new ExcelColumn(
            HeaderOf(a), a.ValueType == AttributeValueType.Number ? ExcelColumnKind.Number : ExcelColumnKind.Text,
            Description: (a.ValueType == AttributeValueType.Number ? "Sayı" : "Metin") + (a.Unit is { } unit ? $" ({unit})" : string.Empty)
                + (a.IncludedInBaseCode ? "; ana koda dahil." : "."),
            Example: string.Empty))];

    public static string HeaderOf(AttributeDefinition attribute) => attribute.Unit is { Length: > 0 } unit ? $"{attribute.Name} ({unit})" : attribute.Name;

    public async Task<IReadOnlyList<ImportOutcome>> ValidateAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken)
    {
        var outcomes = await RunAsync(part, context, cancellationToken);
        db.ChangeTracker.Clear();
        return outcomes;
    }

    public async Task<IReadOnlyList<ImportOutcome>> ApplyAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken)
    {
        var outcomes = await RunAsync(part, context, cancellationToken);
        if (outcomes.Any(o => o.IsInvalid))
        {
            db.ChangeTracker.Clear();
            return outcomes;
        }

        var problem = await writer.SaveTrackedAsync(cancellationToken);
        db.ChangeTracker.Clear();
        known = null;
        return problem is null ? outcomes : [.. outcomes.Select(_ => ImportOutcome.Invalid(CodeColumn, problem.Message!))];
    }

    public Task WrittenAsync(ImportContext context, int written, CancellationToken cancellationToken) => feed.ReferenceDataChangedAsync();

    private async Task<List<ImportOutcome>> RunAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken)
    {
        var target = await CategoryAsync(context.Parameters, cancellationToken);
        known ??= await db.BaseCodes.AsNoTracking().Where(b => b.CategoryId == target.Id)
            .ToDictionaryAsync(b => b.CanonicalCode, b => b.Id, StringComparer.Ordinal, cancellationToken);
        var attributes = AttributesOf(target);
        var outcomes = new List<ImportOutcome>();
        foreach (var row in part)
        {
            if (row.Has(CategoryColumn) && SearchText.Fold(row[CategoryColumn]) is var folded
                && folded != SearchText.Fold(target.Name) && folded != SearchText.Fold(target.CodePrefix))
            {
                outcomes.Add(ImportOutcome.Invalid(CategoryColumn, $"Bu şablon {target.Name} kategorisi için; satır '{row[CategoryColumn]}' yazıyor."));
                continue;
            }

            var resolved = await writer.ResolveAsync(target.CodeScheme, row[CodeColumn], null, cancellationToken);
            if (resolved.CanonicalCode is not { } canonical)
            {
                outcomes.Add(ImportOutcome.Invalid(CodeColumn, resolved.Problem!));
                continue;
            }

            if (!context.TryClaim(canonical, row.Number, out var firstRow))
            {
                outcomes.Add(ImportOutcome.Invalid(CodeColumn, ImportContext.SameAs(firstRow)));
                continue;
            }

            var issues = new List<ExcelCellIssue>();
            var cells = new Dictionary<Guid, AttributeValue>();
            foreach (var attribute in attributes.Where(a => row.Has(HeaderOf(a))))
            {
                var text = row[HeaderOf(attribute)];
                if (attribute.ValueType == AttributeValueType.Text)
                {
                    cells[attribute.Id] = new AttributeValue(attribute.Id, null, text);
                }
                else if (ExcelValue.TryDecimal(row, HeaderOf(attribute), out var number, out var error))
                {
                    cells[attribute.Id] = new AttributeValue(attribute.Id, number, null);
                }
                else
                {
                    issues.Add(new(HeaderOf(attribute), error));
                }
            }

            if (issues.Count > 0)
            {
                outcomes.Add(ImportOutcome.Invalid(issues));
                continue;
            }

            if (!known.TryGetValue(canonical, out var id))
            {
                var added = await writer.AddAsync(new SaveBaseCodeRequest(row[CodeColumn], target.Id, [.. cells.Values]), cancellationToken);
                outcomes.Add(added.Error is { } error ? ImportOutcome.Invalid(ColumnOf(error.Message), error.Message!) : ImportOutcome.Create);
                continue;
            }

            if (!context.Updates || cells.Count == 0)
            {
                outcomes.Add(ImportOutcome.Unchanged);
                continue;
            }

            var tracked = await db.BaseCodes.Include(b => b.Values).Include(b => b.Belt).SingleAsync(b => b.Id == id, cancellationToken);
            var values = tracked.Values.ToDictionary(v => v.AttributeId, v => new AttributeValue(v.AttributeId, v.NumberValue, v.TextValue));
            var before = values.Values.ToHashSet();
            foreach (var (attributeId, value) in cells)
            {
                values[attributeId] = value;
            }

            if (values.Values.ToHashSet().SetEquals(before))
            {
                db.Entry(tracked).State = EntityState.Detached;
                outcomes.Add(ImportOutcome.Unchanged);
                continue;
            }

            var problem = await writer.ChangeAsync(tracked, new SaveBaseCodeRequest(tracked.Code, target.Id, [.. values.Values]), cancellationToken);
            outcomes.Add(problem is not null ? ImportOutcome.Invalid(ColumnOf(problem.Message), problem.Message!) : ImportOutcome.Update);
        }

        return outcomes;
    }

    /// <summary>A value problem names the attribute in quotes; it goes under that attribute's column when it can be found.</summary>
    private string ColumnOf(string? message)
    {
        var attribute = category is null ? null : AttributesOf(category).FirstOrDefault(a => message?.Contains($"\"{a.Name}\"", StringComparison.Ordinal) == true);
        return attribute is null ? CodeColumn : HeaderOf(attribute);
    }

    /// <summary>The attributes that are columns, in column order: none in a belt category, whose sizes come from the code.</summary>
    public static List<AttributeDefinition> AttributesOf(Category category) =>
        category.CodeScheme == CodeScheme.Belt ? [] : [.. category.Attributes.OrderBy(a => a.SortOrder)];

    private async Task<Category> CategoryAsync(IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken)
    {
        if (category is not null)
        {
            return category;
        }

        if (!parameters.TryGetValue(ParameterName, out var text) || !Guid.TryParse(text, CultureInfo.InvariantCulture, out var id))
        {
            throw new ImportParameterException("Ana kod şablonu için bir kategori seçin.");
        }

        category = await db.Categories.AsNoTracking().Include(c => c.Attributes).SingleOrDefaultAsync(c => c.Id == id, cancellationToken)
            ?? throw new ImportParameterException("Kategori bulunamadı.");
        return category;
    }
}
