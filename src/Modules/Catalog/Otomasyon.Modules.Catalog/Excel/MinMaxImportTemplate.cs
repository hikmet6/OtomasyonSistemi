using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Catalog.Writing;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Excel;

/// <summary>
/// The "Min/maks" Excel template (issue 13): a card's minimum and maximum at a location. Always a card update, whatever
/// the mode: the card's location levels get the row's location added or changed, through the writer's levels-only path
/// (<see cref="ProductWriter.LevelsManyAsync"/>): nothing else of the card is read again or changed, no base code is opened
/// (fix round, engine M-3). A card's rows are grouped into one update (one part never
/// splits a card). A blank Min or Maks keeps the current value; removing a level is done on the screen.
/// </summary>
internal sealed class MinMaxImportTemplate(CatalogDbContext db, ProductWriter writer, IBranchDirectory branches) : IImportTemplate
{
    public const string InternalCodeColumn = "İç kod";
    public const string BrandColumn = "Marka";
    public const string DesignationColumn = "Tam kod";
    public const string LocationColumn = "Lokasyon kodu";
    public const string MinColumn = "Min";
    public const string MaxColumn = "Maks";

    private CatalogNames? names;
    private Dictionary<string, BranchInfo>? locations;

    public string Key => "min-maks";

    public string Title => "Min-maks";

    public IReadOnlyList<ExcelColumn> Columns { get; } =
    [
        new(InternalCodeColumn, ExcelColumnKind.Code, IsKey: true, Description: "Kartın iç kodu; boşsa kart Marka + Tam kod ile bulunur.", Example: "RUL-000001"),
        new(BrandColumn, IsKey: true, Description: "Marka adı (İç kod boşsa).", Example: ""),
        new(DesignationColumn, ExcelColumnKind.Code, IsKey: true, Description: "Tam kod (İç kod boşsa).", Example: ""),
        new(LocationColumn, ExcelColumnKind.Code, Required: true, IsKey: true, Description: "Lokasyon kodu.", Example: "MERKEZ"),
        new(MinColumn, ExcelColumnKind.Number, Description: "En az stok; boşsa mevcut değer kalır.", Example: "5"),
        new(MaxColumn, ExcelColumnKind.Number, Description: "En çok stok; boşsa mevcut değer kalır.", Example: "20"),
    ];

    public string ImportPermission => CatalogPermissions.ProductsImport;

    public string? ExportPermission => CatalogPermissions.ProductsExport;

    public string? ExportKey => "min-maks";

    /// <summary>Always an update of the card: the mode does not change what a row does.</summary>
    public bool SupportsUpdate => false;

    public IReadOnlyList<string> GuideNotes { get; } =
    [
        "Her satır bir kartın bir lokasyondaki min/maks değeridir; kartın başka alanı değişmez.",
        "Boş Min ya da Maks hücresi mevcut değere dokunmaz; min/maks kaldırmak ekrandan yapılır.",
    ];

    /// <summary>A card's rows stay in one part (they are one update).</summary>
    public IEnumerable<IReadOnlyList<ExcelRow>> Partition(IReadOnlyList<ExcelRow> rows)
    {
        var part = new List<ExcelRow>();
        foreach (var card in rows.GroupBy(CardKeyOf))
        {
            if (part.Count > 0 && part.Count + card.Count() > 500)
            {
                yield return part;
                part = [];
            }

            part.AddRange(card);
        }

        if (part.Count > 0)
        {
            yield return part;
        }
    }

    public async Task<IReadOnlyList<ImportOutcome>> ValidateAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken)
    {
        var (outcomes, cards) = await PlanAsync(part, context, cancellationToken);
        var results = await writer.LevelsManyAsync([.. cards.Select(c => (c.ProductId, c.Levels))], write: false, cancellationToken);
        return Merge(part, outcomes, cards, results);
    }

    public async Task<IReadOnlyList<ImportOutcome>> ApplyAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken)
    {
        var (outcomes, cards) = await PlanAsync(part, context, cancellationToken);
        if (outcomes.Values.Any(o => o.IsInvalid))
        {
            // Changed since the check: the part writes nothing and the engine stops (fix round, engine M-1).
            return [.. part.Select(row => outcomes[row.Number])];
        }

        var results = await writer.LevelsManyAsync([.. cards.Select(c => (c.ProductId, c.Levels))], write: true, cancellationToken);
        return Merge(part, outcomes, cards, results);
    }

    public Task WrittenAsync(ImportContext context, int written, CancellationToken cancellationToken) => writer.BulkFinishedAsync(cancellationToken);

    private sealed record CardPlan(Guid ProductId, IReadOnlyList<LocationLevel> Levels, IReadOnlyList<ExcelRow> Rows);

    private static List<ImportOutcome> Merge(
        IReadOnlyList<ExcelRow> part, Dictionary<int, ImportOutcome> outcomes, List<CardPlan> cards, IReadOnlyList<WriteError?> results)
    {
        foreach (var (plan, result) in cards.Zip(results))
        {
            foreach (var row in plan.Rows)
            {
                outcomes[row.Number] = result is { } error
                    ? ImportOutcome.Invalid(error.Field == "locationLevels" ? MinColumn : InternalCodeColumn, error.Message ?? "Kart bulunamadı.")
                    : outcomes[row.Number];
            }
        }

        return [.. part.Select(row => outcomes[row.Number])];
    }

    private async Task<(Dictionary<int, ImportOutcome> Outcomes, List<CardPlan> Cards)> PlanAsync(
        IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken)
    {
        names ??= await CatalogNames.LoadAsync(db, cancellationToken);
        locations ??= (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Code.ToUpperInvariant(), StringComparer.Ordinal);
        var internalCodes = part.Where(r => r.Has(InternalCodeColumn)).Select(r => ExcelValue.Upper(r[InternalCodeColumn])).Distinct().ToList();
        var byInternalCode = internalCodes.Count == 0 ? []
            : await db.Products.AsNoTracking().Where(p => internalCodes.Contains(p.InternalCode)).ToDictionaryAsync(p => p.InternalCode, p => p.Id, StringComparer.Ordinal, cancellationToken);
        var keys = part.Where(r => !r.Has(InternalCodeColumn) && names.Brand(r[BrandColumn]).Brand is not null)
            .Select(r => (names.Brand(r[BrandColumn]).Brand!.Id, CodeNormalizer.Normalize(r[DesignationColumn])));
        var byKey = await writer.FindByKeysAsync(keys, cancellationToken);

        var outcomes = new Dictionary<int, ImportOutcome>();
        var wanted = new Dictionary<Guid, List<(ExcelRow Row, Guid BranchId, decimal? Min, decimal? Max)>>();
        foreach (var row in part)
        {
            var issues = new List<ExcelCellIssue>();
            Guid? productId = null;
            if (row.Has(InternalCodeColumn))
            {
                productId = byInternalCode.TryGetValue(ExcelValue.Upper(row[InternalCodeColumn]), out var id) ? id : null;
                if (productId is null)
                {
                    issues.Add(new(InternalCodeColumn, $"Kart bulunamadı: '{row[InternalCodeColumn]}'."));
                }
            }
            else if (!row.Has(BrandColumn) || !row.Has(DesignationColumn))
            {
                issues.Add(new(InternalCodeColumn, "Kart için İç kod ya da Marka ve Tam kod yazın."));
            }
            else if (names.Brand(row[BrandColumn]) is { Brand: null } brand)
            {
                issues.Add(new(BrandColumn, brand.Problem ?? CatalogNames.NotFound("Marka", row[BrandColumn], "Tanımlar › Markalar'a")));
            }
            else
            {
                var key = (names.Brand(row[BrandColumn]).Brand!.Id, CodeNormalizer.Normalize(row[DesignationColumn]));
                productId = byKey.TryGetValue(key, out var id) ? id : null;
                if (productId is null)
                {
                    issues.Add(new(DesignationColumn, $"Kart bulunamadı: {row[BrandColumn]} {row[DesignationColumn]} (min/maks yalnız var olan karta yazılır)."));
                }
            }

            var location = locations.GetValueOrDefault(ExcelValue.Upper(row[LocationColumn]));
            if (location is null)
            {
                issues.Add(new(LocationColumn, $"Lokasyon bulunamadı: '{row[LocationColumn]}' (Lokasyonlar'da bu kodla bir lokasyon yok; lokasyon açılmaz)."));
            }

            var min = Number(row, MinColumn, issues);
            var max = Number(row, MaxColumn, issues);
            if (issues.Count == 0 && productId is { } product && !context.TryClaim($"{product}|{location!.Id}", row.Number, out var firstRow))
            {
                issues.Add(new(LocationColumn, ImportContext.SameAs(firstRow)));
            }

            if (issues.Count > 0)
            {
                outcomes[row.Number] = ImportOutcome.Invalid(issues);
                continue;
            }

            if (!wanted.TryGetValue(productId!.Value, out var list))
            {
                wanted[productId.Value] = list = [];
            }

            list.Add((row, location!.Id, min, max));
        }

        var ids = wanted.Keys.ToList();
        var current = (await db.Set<ProductLocationLevel>().AsNoTracking().Where(l => ids.Contains(l.ProductId)).ToListAsync(cancellationToken))
            .ToLookup(l => l.ProductId, l => new LocationLevel(l.BranchId, l.Min, l.Max));
        var cards = new List<CardPlan>();
        foreach (var (id, rows) in wanted)
        {
            var levels = current[id].ToDictionary(l => l.BranchId);
            var changed = false;
            foreach (var (row, branchId, min, max) in rows)
            {
                var old = levels.GetValueOrDefault(branchId);
                var level = new LocationLevel(branchId, min ?? old?.Min, max ?? old?.Max);
                if (level.Min > level.Max)
                {
                    outcomes[row.Number] = ImportOutcome.Invalid(min is null ? MaxColumn : MinColumn, $"Min ({level.Min:0.###}) maks değerinden ({level.Max:0.###}) büyük olamaz.");
                    continue;
                }

                var same = old == level || (old is null && level.Min is null && level.Max is null);
                outcomes[row.Number] = same ? ImportOutcome.Unchanged : old is null ? ImportOutcome.Create : ImportOutcome.Update;
                changed |= !same;
                levels[branchId] = level;
            }

            if (changed && rows.All(r => !outcomes[r.Row.Number].IsInvalid))
            {
                cards.Add(new CardPlan(id, [.. levels.Values], [.. rows.Select(r => r.Row)]));
            }
        }

        return (outcomes, cards);
    }

    private static decimal? Number(ExcelRow row, string column, List<ExcelCellIssue> issues)
    {
        if (!row.Has(column))
        {
            return null;
        }

        if (ExcelValue.TryDecimal(row, column, out var value, out var error))
        {
            return value;
        }

        issues.Add(new(column, error));
        return null;
    }

    private static string CardKeyOf(ExcelRow row) =>
        row.Has(InternalCodeColumn) ? "IC|" + ExcelValue.Upper(row[InternalCodeColumn])
        : $"BK|{SearchText.Fold(row[BrandColumn])}|{CodeNormalizer.Normalize(row[DesignationColumn])}";
}
