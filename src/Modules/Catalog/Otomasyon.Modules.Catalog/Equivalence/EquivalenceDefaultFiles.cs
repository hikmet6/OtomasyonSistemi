using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>A category the defaults open: a group's root (<c>Rulman</c>) or a subcategory under it (<c>Rulman/Sabit Bilyalı</c>).</summary>
internal sealed record DefaultCategoryRow(int Line, string Key, string Name, string Prefix, CodeScheme Scheme)
{
    public string Group => Key.Split('/')[0];

    public bool IsRoot => !Key.Contains('/');
}

/// <summary>One row of the default dictionary; <see cref="Brands"/> empty means every brand, several mean one entry each.</summary>
internal sealed record DefaultAffixRow(
    int Line,
    string Group,
    string Token,
    AffixPosition Position,
    IReadOnlyList<string> Brands,
    IReadOnlyList<string> Classes,
    AffixEffect Effect,
    string? Description,
    AffixSource Source,
    string? Note);

internal enum DefaultRelationKind
{
    ClassRelation,
    Rule,
    Alias,
    ConditionalAlias,
}

/// <summary>One row of the default relations: a class relation, a base code rule or a base code alias.</summary>
internal sealed record DefaultRelationRow(int Line, DefaultRelationKind Kind, string? Group, string From, string To, string? Note);

/// <summary>
/// The default dictionary the owner reviewed, as three semicolon-separated files embedded in the module
/// (<c>Equivalence/Defaults/*.csv</c>): the categories it opens, the affixes and the relations. Pure: a bad row throws
/// with its line number, and the seed tests read every row.
/// </summary>
internal static class EquivalenceDefaultFiles
{
    public const string CategoriesFile = "categories.csv";
    public const string AffixesFile = "affixes.csv";
    public const string RelationsFile = "relations.csv";

    /// <summary>The group keys the owner maps to categories when loading (<c>Rulman</c>, <c>RulmanAksesuar</c>, <c>Lineer</c>, <c>Kayis</c>).</summary>
    public static IReadOnlyList<DefaultCategoryRow> Roots => [.. Categories().Where(c => c.IsRoot)];

    public static IReadOnlyList<DefaultCategoryRow> Categories() => ParseCategories(Read(CategoriesFile));

    public static IReadOnlyList<DefaultAffixRow> Affixes() => ParseAffixes(Read(AffixesFile));

    public static IReadOnlyList<DefaultRelationRow> Relations() => ParseRelations(Read(RelationsFile));

    public static IReadOnlyList<DefaultCategoryRow> ParseCategories(string text) =>
        [.. Rows(text, 4).Select(r => new DefaultCategoryRow(r.Line, Required(r, 0), Required(r, 1), Required(r, 2), r.Cells[3] switch
        {
            "Standart" => CodeScheme.Standard,
            "Kayış" => CodeScheme.Belt,
            var other => throw Bad(r.Line, $"bilinmeyen kod şeması \"{other}\""),
        }))];

    public static IReadOnlyList<DefaultAffixRow> ParseAffixes(string text) =>
        [.. Rows(text, 9).Select(r => new DefaultAffixRow(
            r.Line,
            Required(r, 0),
            Required(r, 1),
            r.Cells[2] switch
            {
                "Sonek" => AffixPosition.Suffix,
                "Önek" => AffixPosition.Prefix,
                "Seri" => AffixPosition.Series,
                var other => throw Bad(r.Line, $"bilinmeyen konum \"{other}\""),
            },
            List(r.Cells[3]),
            List(r.Cells[4]),
            r.Cells[5] switch
            {
                "Nötr" => AffixEffect.Neutral,
                "Belirleyici" => AffixEffect.Determining,
                var other => throw Bad(r.Line, $"bilinmeyen etki \"{other}\""),
            },
            Optional(r.Cells[6]),
            r.Cells[7] switch
            {
                "Excel" => AffixSource.Excel,
                "Elle" => AffixSource.Manual,
                var other => throw Bad(r.Line, $"bilinmeyen kaynak \"{other}\""),
            },
            Optional(r.Cells[8])))];

    public static IReadOnlyList<DefaultRelationRow> ParseRelations(string text) =>
        [.. Rows(text, 5).Select(r => new DefaultRelationRow(
            r.Line,
            r.Cells[0] switch
            {
                "Sınıf" => DefaultRelationKind.ClassRelation,
                "Kural" => DefaultRelationKind.Rule,
                "Eş" => DefaultRelationKind.Alias,
                "Koşullu Eş" => DefaultRelationKind.ConditionalAlias,
                var other => throw Bad(r.Line, $"bilinmeyen tür \"{other}\""),
            },
            Optional(r.Cells[1]),
            Required(r, 2),
            Required(r, 3),
            Optional(r.Cells[4])))];

    private static string Read(string file)
    {
        var assembly = typeof(EquivalenceDefaultFiles).Assembly;
        var name = assembly.GetManifestResourceNames().Single(n => n.EndsWith($".Equivalence.Defaults.{file}", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"Missing resource {name}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>The rows after the header line, each cut into <paramref name="columns"/> cells; the last cell keeps any further semicolons.</summary>
    private static IEnumerable<(int Line, string[] Cells)> Rows(string text, int columns)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        for (var i = 1; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i]))
            {
                continue;
            }

            var cells = lines[i].Split(';', columns).Select(c => c.Trim()).ToArray();
            if (cells.Length != columns)
            {
                throw Bad(i + 1, $"{columns} sütun bekleniyordu, {cells.Length} var");
            }

            yield return (i + 1, cells);
        }
    }

    private static string Required((int Line, string[] Cells) row, int column) =>
        row.Cells[column].Length > 0 ? row.Cells[column] : throw Bad(row.Line, $"{column + 1}. sütun boş");

    private static string? Optional(string cell) => cell.Length == 0 ? null : cell;

    private static string[] List(string cell) => cell.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static InvalidDataException Bad(int line, string problem) => new($"Varsayılan dosyada {line}. satır: {problem}.");
}
