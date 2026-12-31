using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Excel;

/// <summary>What the equivalence templates share: the file is one part, so one transaction and one version raise.</summary>
internal static class EquivalenceImport
{
    public const string RecomputeNote = "Eşdeğerlik anahtarları etkilenen kategorilerde arka planda yeniden hesaplanıyor (Eşdeğerlik › Durum).";

    public static AffixPosition? Position(string text) => SearchText.Fold(text) switch
    {
        "SONEK" => AffixPosition.Suffix,
        "ONEK" => AffixPosition.Prefix,
        "SERI" => AffixPosition.Series,
        _ => null,
    };

    public static string PositionText(AffixPosition position) => position switch
    {
        AffixPosition.Suffix => "Sonek",
        AffixPosition.Prefix => "Önek",
        _ => "Seri",
    };

    public static AffixEffect? Effect(string text) => SearchText.Fold(text) switch
    {
        "NOTR" => AffixEffect.Neutral,
        "BELIRLEYICI" => AffixEffect.Determining,
        _ => null,
    };

    public static string EffectText(AffixEffect effect) => effect == AffixEffect.Neutral ? "Nötr" : "Belirleyici";

    public static BaseCodeAliasKind? AliasKind(string text) => SearchText.Fold(text) switch
    {
        "TAM" => BaseCodeAliasKind.Full,
        "KOSULLU" => BaseCodeAliasKind.Conditional,
        _ => null,
    };

    public static string AliasKindText(BaseCodeAliasKind kind) => kind == BaseCodeAliasKind.Full ? "Tam" : "Koşullu";

    /// <summary>Class codes written with <c>;</c> (the template) or <c>,</c> (the defaults file).</summary>
    public static IReadOnlyList<string> Classes(string text) =>
        [.. text.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    /// <summary>Saves; a unique index broken since the dry run fails every row of the part with the reason.</summary>
    public static async Task<string?> SaveAsync(CatalogDbContext db, EquivalenceVersions versions, IReadOnlyList<EquivalenceScope> scope, CancellationToken cancellationToken)
    {
        if (scope.Count == 0)
        {
            return await SaveAsync(db, cancellationToken);
        }

        var failure = await versions.SaveAndRaiseAsync(() => TrySaveAsync(db, cancellationToken), scope, cancellationToken);
        db.ChangeTracker.Clear();
        return failure;
    }

    /// <summary>The same for a file that changes no key, so raises no version.</summary>
    public static async Task<string?> SaveAsync(CatalogDbContext db, CancellationToken cancellationToken)
    {
        var failure = await TrySaveAsync(db, cancellationToken);
        db.ChangeTracker.Clear();
        return failure;
    }

    private static async Task<string?> TrySaveAsync(CatalogDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException)
        {
            return "Kayıtlardan biri denemeden sonra başka biri tarafından eklendi ya da değiştirildi; yeniden deneyin.";
        }
    }
}

/// <summary>
/// The "Ek kod sözlüğü" Excel template (issue 13). Natural key (Kategori, Konum, Jeton, Marka); an entry's rules are
/// <see cref="AffixWriter"/>'s. An update writes the filled cells (Sınıflar, Etki, Açıklama, Aktif); Kaynak and Not are
/// for the reader only. The equivalence version goes up once per file. A brand must exist (it is not opened here).
/// </summary>
internal sealed class AffixImportTemplate(CatalogDbContext db, EquivalenceVersions versions, ICompanyDirectory company) : IImportTemplate
{
    public const string CategoryColumn = "Kategori";
    public const string PositionColumn = "Konum";
    public const string TokenColumn = "Jeton";
    public const string BrandColumn = "Marka";
    public const string ClassesColumn = "Sınıflar";
    public const string EffectColumn = "Etki";
    public const string DescriptionColumn = "Açıklama";
    public const string ActiveColumn = "Aktif";
    public const string SourceColumn = "Kaynak";
    public const string NoteColumn = "Not";

    public static readonly IReadOnlyList<ExcelColumn> AllColumns =
    [
        new(CategoryColumn, Required: true, IsKey: true, Description: "Kategori adı ya da kod öneki.", Example: "Rulman"),
        new(PositionColumn, Required: true, IsKey: true, Description: "Sonek, Önek ya da Seri.", Example: "Sonek"),
        new(TokenColumn, ExcelColumnKind.Code, Required: true, IsKey: true, Description: "Ek (ör. 2RS, C3, ZZ).", Example: "2RS"),
        new(BrandColumn, IsKey: true, Description: "Boşsa her marka için; doluysa yalnız o marka (marka tanımlı olmalı).", Example: ""),
        new(ClassesColumn, Description: "Sınıf kodları, ; ile (ör. MUHUR-2). Belirleyici ekte en az bir sınıf.", Example: "MUHUR-2"),
        new(EffectColumn, Description: "Nötr ya da Belirleyici; yeni kayıtta zorunlu.", Example: "Belirleyici"),
        new(DescriptionColumn, Description: "Açıklama.", Example: "İki taraflı kauçuk mühürlü"),
        new(ActiveColumn, ExcelColumnKind.Boolean, Description: "Evet / Hayır (boşsa yeni kayıtta Evet).", Example: "Evet"),
        new(SourceColumn, Description: "Bilgi amaçlı; yazılmaz (içe aktarılan kayıt Excel kaynaklıdır).", Example: ""),
        new(NoteColumn, Description: "Bilgi amaçlı; yazılmaz.", Example: ""),
    ];

    private CatalogNames? names;

    public string Key => "ek-kod-sozlugu";

    public string Title => "Ek kod sözlüğü";

    public IReadOnlyList<ExcelColumn> Columns => AllColumns;

    public string ImportPermission => CatalogPermissions.EquivalenceImport;

    public string? ExportPermission => CatalogPermissions.EquivalenceExport;

    public string? ExportKey => "ek-kod-sozlugu";

    public int BatchSize => ExcelLimits.MaxRows;

    public Task<IReadOnlyList<ImportOutcome>> ValidateAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken) =>
        RunAsync(part, context, write: false, cancellationToken);

    public Task<IReadOnlyList<ImportOutcome>> ApplyAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken) =>
        RunAsync(part, context, write: true, cancellationToken);

    public Task WrittenAsync(ImportContext context, int written, CancellationToken cancellationToken)
    {
        context.AddNote(EquivalenceImport.RecomputeNote);
        return Task.CompletedTask;
    }

    private async Task<IReadOnlyList<ImportOutcome>> RunAsync(IReadOnlyList<ExcelRow> part, ImportContext context, bool write, CancellationToken cancellationToken)
    {
        names ??= await CatalogNames.LoadAsync(db, cancellationToken);
        var entries = write ? db.AffixDefinitions : db.AffixDefinitions.AsNoTracking();
        var existing = (await entries.ToListAsync(cancellationToken)).ToDictionary(a => (a.CategoryId, a.Position, a.Token, a.BrandId));
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var scope = new HashSet<EquivalenceScope>();
        var outcomes = new List<ImportOutcome>();
        foreach (var row in part)
        {
            var issues = new List<ExcelCellIssue>();
            var (category, categoryProblem) = names.Category(row[CategoryColumn]);
            if (categoryProblem is not null)
            {
                issues.Add(new(CategoryColumn, categoryProblem));
            }

            var position = EquivalenceImport.Position(row[PositionColumn]);
            if (position is null)
            {
                issues.Add(new(PositionColumn, $"Konum Sonek, Önek ya da Seri olmalı: '{row[PositionColumn]}'."));
            }

            Guid? brandId = null;
            if (row.Has(BrandColumn))
            {
                var (brand, brandProblem) = names.Brand(row[BrandColumn]);
                brandId = brand?.Id;
                if (brand is null)
                {
                    issues.Add(new(BrandColumn, brandProblem ?? CatalogNames.NotFound("Marka", row[BrandColumn], "Tanımlar › Markalar'a")));
                }
            }

            AffixEffect? effect = null;
            if (row.Has(EffectColumn) && (effect = EquivalenceImport.Effect(row[EffectColumn])) is null)
            {
                issues.Add(new(EffectColumn, $"Etki Nötr ya da Belirleyici olmalı: '{row[EffectColumn]}'."));
            }

            bool? active = null;
            if (row.Has(ActiveColumn))
            {
                if (ExcelValue.TryBoolean(row[ActiveColumn], out var value, out var error))
                {
                    active = value;
                }
                else
                {
                    issues.Add(new(ActiveColumn, error));
                }
            }

            if (issues.Count > 0)
            {
                outcomes.Add(ImportOutcome.Invalid(issues));
                continue;
            }

            var token = CodeNormalizer.Normalize(row[TokenColumn]);
            var key = (category!.Id, position!.Value, token, brandId);
            if (!context.TryClaim($"{key.Item1}|{key.Item2}|{token}|{brandId}", row.Number, out var firstRow))
            {
                outcomes.Add(ImportOutcome.Invalid(TokenColumn, ImportContext.SameAs(firstRow)));
                continue;
            }

            existing.TryGetValue(key, out var entry);
            if (entry is not null && !context.Updates)
            {
                outcomes.Add(ImportOutcome.Unchanged);
                continue;
            }

            if (entry is null && effect is null)
            {
                outcomes.Add(ImportOutcome.Invalid(EffectColumn, "Yeni kayıtta etki gerekli (Nötr ya da Belirleyici)."));
                continue;
            }

            var request = new SaveAffixDefinitionRequest(
                row[TokenColumn], position.Value, category.Id, brandId,
                row.Has(ClassesColumn) ? EquivalenceImport.Classes(row[ClassesColumn]) : entry?.Classes ?? [],
                effect ?? entry!.Effect,
                row.Has(DescriptionColumn) ? row[DescriptionColumn] : entry?.Description,
                active ?? entry?.IsActive ?? true);
            var target = entry ?? new AffixDefinition { Id = Guid.CreateVersion7(), CompanyId = companyId, Source = AffixSource.Excel };
            (string, AffixEffect, string?, bool)? before = entry is null ? null : (target.ClassCodes, target.Effect, target.Description, target.IsActive);
            if (await AffixWriter.ApplyAsync(request, target, db, cancellationToken) is { } problem)
            {
                outcomes.Add(ImportOutcome.Invalid(ColumnOf(problem.Field), problem.Message));
                continue;
            }

            if (before == (target.ClassCodes, target.Effect, target.Description, target.IsActive))
            {
                outcomes.Add(ImportOutcome.Unchanged);
                continue;
            }

            if (entry is null && write)
            {
                db.AffixDefinitions.Add(target);
            }

            scope.Add(new EquivalenceScope(target.CategoryId, target.BrandId));
            outcomes.Add(entry is null ? ImportOutcome.Create : ImportOutcome.Update);
        }

        if (!write || outcomes.Any(o => o.IsInvalid) || scope.Count == 0)
        {
            db.ChangeTracker.Clear();
            return outcomes;
        }

        var failure = await EquivalenceImport.SaveAsync(db, versions, [.. scope], cancellationToken);
        return failure is null ? outcomes : [.. outcomes.Select(_ => ImportOutcome.Invalid(TokenColumn, failure))];
    }

    private static string ColumnOf(string field) => field switch
    {
        "categoryId" => CategoryColumn,
        "brandId" => BrandColumn,
        "position" => PositionColumn,
        "effect" => EffectColumn,
        "classes" => ClassesColumn,
        "description" => DescriptionColumn,
        _ => TokenColumn,
    };
}

/// <summary>
/// The "Sınıf ilişkileri" Excel template (issue 13). Natural key the two classes in either order; the rules are
/// <see cref="EquivalenceTableRules.Relation"/>. A relation is read at query time and changes no key, so, as on the
/// screen, the file raises no version: the snapshot and the search index read it again.
/// </summary>
internal sealed class ClassRelationImportTemplate(CatalogDbContext db, ICompanyDirectory company, ICatalogChangeFeed feed) : IImportTemplate
{
    public const string ClassAColumn = "Sınıf A";
    public const string ClassBColumn = "Sınıf B";
    public const string NoteColumn = "Not";

    public static readonly IReadOnlyList<ExcelColumn> AllColumns =
    [
        new(ClassAColumn, ExcelColumnKind.Code, Required: true, IsKey: true, Description: "Sözlükte geçen bir sınıf kodu.", Example: "MUHUR-2"),
        new(ClassBColumn, ExcelColumnKind.Code, Required: true, IsKey: true, Description: "Koşullu eşi olan sınıf kodu.", Example: "MUHUR-2-TEMASSIZ"),
        new(NoteColumn, Description: "Not.", Example: ""),
    ];

    public string Key => "sinif-iliskileri";

    public string Title => "Sınıf ilişkileri";

    public IReadOnlyList<ExcelColumn> Columns => AllColumns;

    public string ImportPermission => CatalogPermissions.EquivalenceImport;

    public string? ExportPermission => CatalogPermissions.EquivalenceExport;

    public string? ExportKey => "sinif-iliskileri";

    public int BatchSize => ExcelLimits.MaxRows;

    public Task<IReadOnlyList<ImportOutcome>> ValidateAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken) =>
        RunAsync(part, context, write: false, cancellationToken);

    public Task<IReadOnlyList<ImportOutcome>> ApplyAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken) =>
        RunAsync(part, context, write: true, cancellationToken);

    public Task WrittenAsync(ImportContext context, int written, CancellationToken cancellationToken) => feed.DefinitionsChangedAsync();

    private async Task<IReadOnlyList<ImportOutcome>> RunAsync(IReadOnlyList<ExcelRow> part, ImportContext context, bool write, CancellationToken cancellationToken)
    {
        var used = (await db.AffixDefinitions.AsNoTracking().Select(d => d.ClassCodes).ToListAsync(cancellationToken))
            .SelectMany(AffixDefinition.SplitClasses).ToHashSet(StringComparer.Ordinal);
        var relations = write ? db.EquivalenceClassRelations : db.EquivalenceClassRelations.AsNoTracking();
        var existing = (await relations.ToListAsync(cancellationToken)).ToDictionary(r => (r.ClassA, r.ClassB));
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var outcomes = new List<ImportOutcome>();
        foreach (var row in part)
        {
            var (low, high, note, field, message) = EquivalenceTableRules.Relation(new SaveClassRelationRequest(row[ClassAColumn], row[ClassBColumn], row[NoteColumn]), used);
            if (field is not null)
            {
                outcomes.Add(ImportOutcome.Invalid(field switch { "classA" => ClassAColumn, "note" => NoteColumn, _ => ClassBColumn }, message!));
                continue;
            }

            if (!context.TryClaim($"{low}|{high}", row.Number, out var firstRow))
            {
                outcomes.Add(ImportOutcome.Invalid(ClassBColumn, ImportContext.SameAs(firstRow)));
                continue;
            }

            if (existing.TryGetValue((low, high), out var relation))
            {
                var changes = context.Updates && row.Has(NoteColumn) && relation.Note != note;
                if (changes && write)
                {
                    relation.Note = note;
                }

                outcomes.Add(changes ? ImportOutcome.Update : ImportOutcome.Unchanged);
                continue;
            }

            if (write)
            {
                db.EquivalenceClassRelations.Add(new EquivalenceClassRelation { Id = Guid.CreateVersion7(), CompanyId = companyId, ClassA = low, ClassB = high, Note = note });
            }

            outcomes.Add(ImportOutcome.Create);
        }

        if (!write || outcomes.Any(o => o.IsInvalid))
        {
            db.ChangeTracker.Clear();
            return outcomes;
        }

        var failure = await EquivalenceImport.SaveAsync(db, cancellationToken);
        return failure is null ? outcomes : [.. outcomes.Select(_ => ImportOutcome.Invalid(ClassBColumn, failure))];
    }
}

/// <summary>
/// The "Ana kod eşleri" Excel template (issue 13). Natural key (Kategori, Kimden); the rules are
/// <see cref="EquivalenceTableRules.Alias"/>, checked against the category's other pairs and the file's earlier rows (no
/// chains). A Tam pair changes keys: the version goes up once per file for the categories involved; Koşullu pairs raise none.
/// </summary>
internal sealed class BaseCodeAliasImportTemplate(CatalogDbContext db, EquivalenceVersions versions, ICompanyDirectory company, ICatalogChangeFeed feed) : IImportTemplate
{
    public const string CategoryColumn = "Kategori";
    public const string FromColumn = "Kimden";
    public const string ToColumn = "Kime";
    public const string KindColumn = "Tür";
    public const string NoteColumn = "Not";

    public static readonly IReadOnlyList<ExcelColumn> AllColumns =
    [
        new(CategoryColumn, Required: true, IsKey: true, Description: "Kategori adı ya da kod öneki.", Example: "Rulman"),
        new(FromColumn, ExcelColumnKind.Code, Required: true, IsKey: true, Description: "Okunan ana kod.", Example: "3206"),
        new(ToColumn, ExcelColumnKind.Code, Required: true, Description: "Eşi olan ana kod (zincir olmaz: doğrudan son kodu yazın).", Example: "5206"),
        new(KindColumn, Description: "Tam ya da Koşullu; yeni kayıtta zorunlu.", Example: "Koşullu"),
        new(NoteColumn, Description: "Not.", Example: ""),
    ];

    private CatalogNames? names;

    public string Key => "ana-kod-esleri";

    public string Title => "Ana kod eşleri";

    public IReadOnlyList<ExcelColumn> Columns => AllColumns;

    public string ImportPermission => CatalogPermissions.EquivalenceImport;

    public string? ExportPermission => CatalogPermissions.EquivalenceExport;

    public string? ExportKey => "ana-kod-esleri";

    public int BatchSize => ExcelLimits.MaxRows;

    public Task<IReadOnlyList<ImportOutcome>> ValidateAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken) =>
        RunAsync(part, context, write: false, cancellationToken);

    public Task<IReadOnlyList<ImportOutcome>> ApplyAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken) =>
        RunAsync(part, context, write: true, cancellationToken);

    public async Task WrittenAsync(ImportContext context, int written, CancellationToken cancellationToken)
    {
        await feed.DefinitionsChangedAsync();
        context.AddNote(EquivalenceImport.RecomputeNote);
    }

    private async Task<IReadOnlyList<ImportOutcome>> RunAsync(IReadOnlyList<ExcelRow> part, ImportContext context, bool write, CancellationToken cancellationToken)
    {
        names ??= await CatalogNames.LoadAsync(db, cancellationToken);
        var aliases = await (write ? db.BaseCodeAliases : db.BaseCodeAliases.AsNoTracking()).ToListAsync(cancellationToken);
        var pairs = aliases.ToDictionary(a => a.Id, a => (a.CategoryId, a.FromCode, a.ToCode));
        var byKey = aliases.ToDictionary(a => (a.CategoryId, a.FromCode));
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var scope = new HashSet<EquivalenceScope>();
        var outcomes = new List<ImportOutcome>();
        foreach (var row in part)
        {
            var (category, categoryProblem) = names.Category(row[CategoryColumn]);
            if (category is null)
            {
                outcomes.Add(ImportOutcome.Invalid(CategoryColumn, categoryProblem!));
                continue;
            }

            BaseCodeAliasKind? kind = null;
            if (row.Has(KindColumn) && (kind = EquivalenceImport.AliasKind(row[KindColumn])) is null)
            {
                outcomes.Add(ImportOutcome.Invalid(KindColumn, $"Tür Tam ya da Koşullu olmalı: '{row[KindColumn]}'."));
                continue;
            }

            var from = CodeNormalizer.Normalize(row[FromColumn]);
            if (!context.TryClaim($"{category.Id}|{from}", row.Number, out var firstRow))
            {
                outcomes.Add(ImportOutcome.Invalid(FromColumn, ImportContext.SameAs(firstRow)));
                continue;
            }

            byKey.TryGetValue((category.Id, from), out var alias);
            if (alias is not null && !context.Updates)
            {
                outcomes.Add(ImportOutcome.Unchanged);
                continue;
            }

            if (alias is null && kind is null)
            {
                outcomes.Add(ImportOutcome.Invalid(KindColumn, "Yeni kayıtta tür gerekli (Tam ya da Koşullu)."));
                continue;
            }

            var request = new SaveBaseCodeAliasRequest(
                category.Id, row[FromColumn], row.Has(ToColumn) ? row[ToColumn] : alias!.ToCode, kind ?? alias!.Kind,
                row.Has(NoteColumn) ? row[NoteColumn] : alias?.Note);
            var others = pairs.Where(p => p.Value.CategoryId == category.Id && p.Key != alias?.Id).Select(p => (p.Value.FromCode, p.Value.ToCode));
            var (checkedFrom, to, note, field, message) = EquivalenceTableRules.Alias(request, others);
            if (field is not null)
            {
                outcomes.Add(ImportOutcome.Invalid(field switch { "fromCode" => FromColumn, "kind" => KindColumn, "note" => NoteColumn, _ => ToColumn }, message!));
                continue;
            }

            if (alias is not null && alias.ToCode == to && alias.Kind == request.Kind && alias.Note == note)
            {
                outcomes.Add(ImportOutcome.Unchanged);
                continue;
            }

            var id = alias?.Id ?? Guid.CreateVersion7();
            pairs[id] = (category.Id, checkedFrom, to);
            if (alias?.Kind == BaseCodeAliasKind.Full || request.Kind == BaseCodeAliasKind.Full)
            {
                scope.Add(new EquivalenceScope(category.Id, null));
            }

            if (write)
            {
                var target = alias ?? new BaseCodeAlias { Id = id, CompanyId = companyId, CategoryId = category.Id, FromCode = checkedFrom };
                target.ToCode = to;
                target.Kind = request.Kind;
                target.Note = note;
                if (alias is null)
                {
                    db.BaseCodeAliases.Add(target);
                }
            }

            outcomes.Add(alias is null ? ImportOutcome.Create : ImportOutcome.Update);
        }

        if (!write || outcomes.Any(o => o.IsInvalid))
        {
            db.ChangeTracker.Clear();
            return outcomes;
        }

        var failure = await EquivalenceImport.SaveAsync(db, versions, [.. scope], cancellationToken);
        return failure is null ? outcomes : [.. outcomes.Select(_ => ImportOutcome.Invalid(FromColumn, failure))];
    }
}
