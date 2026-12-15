using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Belts;

/// <summary>
/// The "Kayış profilleri" Excel template (issue 13; issue 06's acceptance: the profile table goes in and out by Excel).
/// Natural key: the canonical code. The rules are <see cref="BeltProfileWriter"/>'s, the screen's: a profile some base code
/// uses keeps its code, kind, length type and entered offsets (such a change is an invalid row). A blank offset stays blank
/// (no invented value). The whole file is one part, so one transaction and one equivalence version raise.
/// </summary>
internal sealed class BeltProfileImportTemplate(
    CatalogDbContext db, BeltProfileWriter writer, EquivalenceVersions versions, ICompanyDirectory company) : IImportTemplate
{
    public const string CodeColumn = "Kod";
    public const string KindColumn = "Tür";
    public const string StructureColumn = "Yapı";
    public const string WidthColumn = "Üst genişlik";
    public const string HeightColumn = "Yükseklik";
    public const string LengthTypeColumn = "Varsayılan uzunluk tipi";
    public const string EffectiveColumn = "Lw-Li farkı";
    public const string OuterColumn = "La-Li farkı";
    public const string EquivalentsColumn = "Eş profiller";
    public const string NoteColumn = "Açıklama";
    public const string ActiveColumn = "Aktif";

    public static readonly IReadOnlyList<ExcelColumn> AllColumns =
    [
        new(CodeColumn, ExcelColumnKind.Code, Required: true, IsKey: true, Description: "Profil kodu (ör. SPB, XPB, 8M).", Example: "SPB"),
        new(KindColumn, Description: "Klasik, Dar, Triger ya da Poly-V; yeni profilde zorunlu.", Example: "Dar"),
        new(StructureColumn, Description: "V kayışta Düz ya da Dişli; triger ve poly-V\x27de boş.", Example: "Düz"),
        new(WidthColumn, ExcelColumnKind.Number, Description: "Üst genişlik, mm.", Example: "16,3"),
        new(HeightColumn, ExcelColumnKind.Number, Description: "Yükseklik, mm.", Example: "13"),
        new(LengthTypeColumn, Description: "V kayışta Li, Lw ya da La; triger ve poly-V\x27de boş.", Example: "Lw"),
        new(EffectiveColumn, ExcelColumnKind.Number, Description: "Lw − Li farkı, mm. Bilinmiyorsa boş bırakın.", Example: "40"),
        new(OuterColumn, ExcelColumnKind.Number, Description: "La − Li farkı, mm. Bilinmiyorsa boş bırakın.", Example: "60"),
        new(EquivalentsColumn, Description: "Eş profil kodları, ; ile (ör. XPB). Dolu hücre eş listesinin tamamıdır; yazılmayan eşlik kaldırılır. Aynı dosyadaki yeni profiller de yazılabilir.", Example: "XPB"),
        new(NoteColumn, Description: "Açıklama.", Example: ""),
        new(ActiveColumn, ExcelColumnKind.Boolean, Description: "Evet / Hayır (boşsa yeni profilde Evet).", Example: "Evet"),
    ];

    private Snapshot? snapshot;

    public string Key => "kayis-profilleri";

    public string Title => "Kayış profilleri";

    public IReadOnlyList<ExcelColumn> Columns => AllColumns;

    public string ImportPermission => CatalogPermissions.DefinitionsImport;

    public string? ExportPermission => CatalogPermissions.DefinitionsExport;

    public string? ExportKey => "kayis-profilleri";

    public int BatchSize => ExcelLimits.MaxRows;

    public IReadOnlyList<string> GuideNotes { get; } =
    [
        "Ana kodda kullanılan profilin kodu, türü, varsayılan uzunluk tipi ve girilmiş Li/Lw/La farkları değiştirilemez; boş bir fark doldurulabilir.",
        "Boş hücre bir değeri silmez: güncellemede yalnız dolu hücreler yazılır.",
        "Eş profiller hücresi doluysa eş listesinin tamamıdır: yazılmayan eşlik kaldırılır (iki profilin satırında da). Boş hücre eşliklere dokunmaz; başka bir satır bu profili eş olarak yazar ya da çıkarırsa o satıra uyulur.",
    ];

    public string? KeyOf(ExcelRow row) => CodeNormalizer.Normalize(row[CodeColumn]);

    /// <summary>A profile as a row of this template; the export writes the same columns, so an exported file imports unchanged.</summary>
    public static IReadOnlyList<object?> Row(BeltProfile p, IEnumerable<string> equivalentCodes) =>
    [
        p.Code, KindText(p.Kind), p.Structure is { } s ? StructureText(s) : null, p.TopWidthMm, p.HeightMm,
        p.DefaultLengthType?.ToString(), p.EffectiveOffsetMm, p.OuterOffsetMm, string.Join("; ", equivalentCodes), p.Note, p.IsActive,
    ];

    public static string KindText(BeltKind kind) => kind switch
    {
        BeltKind.Classic => "Klasik",
        BeltKind.Narrow => "Dar",
        BeltKind.Timing => "Triger",
        _ => "Poly-V",
    };

    public static string StructureText(BeltStructure structure) => structure == BeltStructure.Plain ? "Düz" : "Dişli";

    public async Task<IReadOnlyList<ImportOutcome>> ValidateAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken)
    {
        var known = await SnapshotAsync(cancellationToken);
        var plans = Plan(part, known, context);
        var outcomes = new List<ImportOutcome>();
        foreach (var plan in plans)
        {
            if (plan.Outcome is not null)
            {
                outcomes.Add(plan.Outcome);
                continue;
            }

            var check = plan.Existing ?? new BeltProfile { Id = plan.Id };
            var problem = await writer.ApplyAsync(plan.Request!, check, known.Used.Contains(check.Id), cancellationToken, known.Pending, checkOnly: true);
            outcomes.Add(problem is not null ? ImportOutcome.Invalid(ColumnOf(problem.Field), problem.Message)
                : plan.Existing is null ? ImportOutcome.Create
                : Same(plan.Request!, plan.Start!) ? ImportOutcome.Unchanged
                : ImportOutcome.Update);
        }

        return outcomes;
    }

    public async Task<IReadOnlyList<ImportOutcome>> ApplyAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken)
    {
        snapshot = null;
        var known = await SnapshotAsync(cancellationToken);
        var plans = Plan(part, known, context);
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var ids = plans.Select(x => x.Id).ToList();
        var tracked = await db.BeltProfiles.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, cancellationToken);
        foreach (var plan in plans.Where(p => p.Outcome is null && p.Existing is null))
        {
            var profile = new BeltProfile { Id = plan.Id, CompanyId = companyId };
            db.BeltProfiles.Add(profile);
            tracked[plan.Id] = profile;
        }

        var outcomes = new List<ImportOutcome>();
        foreach (var plan in plans)
        {
            if (plan.Outcome is not null)
            {
                outcomes.Add(plan.Outcome);
                continue;
            }

            var profile = tracked[plan.Id];
            if (plan.Existing is not null && Same(plan.Request!, plan.Start!))
            {
                outcomes.Add(ImportOutcome.Unchanged);
                continue;
            }

            var problem = await writer.ApplyAsync(plan.Request!, profile, known.Used.Contains(plan.Id), cancellationToken, known.Pending);
            outcomes.Add(problem is not null ? ImportOutcome.Invalid(ColumnOf(problem.Field), problem.Message)
                : plan.Existing is null ? ImportOutcome.Create : ImportOutcome.Update);
        }

        if (outcomes.Any(o => o.IsInvalid) || !outcomes.Any(o => o.Writes))
        {
            db.ChangeTracker.Clear();
            return outcomes;
        }

        string? failure = null;
        await versions.SaveAndRaiseAsync(
            async () =>
            {
                try
                {
                    await db.SaveChangesAsync(cancellationToken);
                    return null;
                }
                catch (DbUpdateException)
                {
                    failure = "Profiller denemeden sonra başka biri tarafından değiştirildi; yeniden deneyin.";
                    return failure;
                }
            },
            await versions.BeltScopeAsync(cancellationToken),
            cancellationToken);
        db.ChangeTracker.Clear();
        return failure is null ? outcomes : [.. outcomes.Select(_ => ImportOutcome.Invalid(CodeColumn, failure))];
    }

    private sealed record Snapshot(
        Dictionary<string, BeltProfile> ByCode, Dictionary<Guid, List<Guid>> Pairs, HashSet<Guid> Used, Dictionary<string, Guid> NewIds)
    {
        public HashSet<Guid> Pending { get; } = [];
    }

    private sealed record RowPlan(
        Guid Id, BeltProfile? Existing, SaveBeltProfileRequest? Start, SaveBeltProfileRequest? Request, ImportOutcome? Outcome,
        bool Named = false, string Code = "");

    private async Task<Snapshot> SnapshotAsync(CancellationToken cancellationToken)
    {
        if (snapshot is not null)
        {
            return snapshot;
        }

        var profiles = await db.BeltProfiles.AsNoTracking().ToListAsync(cancellationToken);
        var pairs = await db.BeltProfileEquivalences.AsNoTracking().ToListAsync(cancellationToken);
        var used = await db.BeltSpecs.AsNoTracking().Select(s => s.ProfileId).Distinct().ToListAsync(cancellationToken);
        snapshot = new Snapshot(
            profiles.ToDictionary(p => p.CanonicalCode, StringComparer.Ordinal),
            profiles.ToDictionary(p => p.Id, p => pairs.Where(e => e.ProfileAId == p.Id || e.ProfileBId == p.Id).Select(e => BeltProfileEndpoints.Other(e, p.Id)).ToList()),
            [.. used],
            new Dictionary<string, Guid>(StringComparer.Ordinal));
        return snapshot;
    }

    /// <summary>Reads every row into a request: new codes get an id first, so rows may name each other as equivalents.</summary>
    private static List<RowPlan> Plan(IReadOnlyList<ExcelRow> part, Snapshot known, ImportContext context)
    {
        foreach (var row in part)
        {
            var canonical = CodeNormalizer.Normalize(row[CodeColumn]);
            if (canonical.Length > 0 && !known.ByCode.ContainsKey(canonical) && !known.NewIds.ContainsKey(canonical))
            {
                var id = Guid.CreateVersion7();
                known.NewIds[canonical] = id;
                known.Pending.Add(id);
            }
        }

        var plans = new List<RowPlan>();
        foreach (var row in part)
        {
            var canonical = CodeNormalizer.Normalize(row[CodeColumn]);
            known.ByCode.TryGetValue(canonical, out var existing);
            var id = existing?.Id ?? known.NewIds.GetValueOrDefault(canonical);
            if (existing is not null && !context.Updates)
            {
                plans.Add(new RowPlan(id, existing, null, null, ImportOutcome.Unchanged));
                continue;
            }

            var start = existing is null
                ? new SaveBeltProfileRequest(row[CodeColumn], 0)
                : new SaveBeltProfileRequest(existing.Code, existing.Kind, existing.Structure, existing.TopWidthMm, existing.HeightMm,
                    existing.DefaultLengthType, existing.EffectiveOffsetMm, existing.OuterOffsetMm, existing.IsActive, existing.Note,
                    known.Pairs.GetValueOrDefault(existing.Id) ?? []);
            var (request, issues) = Read(row, start, existing is null, known);
            plans.Add(issues.Count > 0
                ? new RowPlan(id, existing, start, null, ImportOutcome.Invalid(issues))
                : new RowPlan(id, existing, start, request, null, row.Has(EquivalentsColumn), row[CodeColumn]));
        }

        return Reconcile(plans);
    }

    /// <summary>
    /// A pair belongs to two profiles, so the rows must agree: a row that leaves "Eş profiller" empty takes the pairs the
    /// filled rows give it (added or removed), and two filled rows that disagree about each other are invalid; otherwise
    /// the result would depend on the row order.
    /// </summary>
    private static List<RowPlan> Reconcile(List<RowPlan> plans)
    {
        var named = plans.Where(p => p.Request is not null && p.Named).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        var result = new List<RowPlan>();
        foreach (var plan in plans)
        {
            if (plan.Request is null)
            {
                result.Add(plan);
                continue;
            }

            var own = (plan.Request.EquivalentProfileIds ?? []).ToHashSet();
            if (plan.Named)
            {
                var disagreeing = named.Values
                    .Where(other => other.Id != plan.Id && own.Contains(other.Id) != (other.Request!.EquivalentProfileIds ?? []).Contains(plan.Id))
                    .Select(other => other.Code)
                    .ToList();
                result.Add(disagreeing.Count == 0 ? plan : plan with
                {
                    Request = null,
                    Outcome = ImportOutcome.Invalid(EquivalentsColumn,
                        $"Eş profiller şu satırlarla çelişiyor: {string.Join(", ", disagreeing)}. Bir eşlik iki profilin satırında da aynı yazılmalı."),
                });
                continue;
            }

            foreach (var other in named.Values.Where(o => o.Id != plan.Id))
            {
                if ((other.Request!.EquivalentProfileIds ?? []).Contains(plan.Id))
                {
                    own.Add(other.Id);
                }
                else
                {
                    own.Remove(other.Id);
                }
            }

            result.Add(plan with { Request = plan.Request with { EquivalentProfileIds = [.. own] } });
        }

        return result;
    }

    private static (SaveBeltProfileRequest Request, List<ExcelCellIssue> Issues) Read(ExcelRow row, SaveBeltProfileRequest start, bool isNew, Snapshot known)
    {
        var issues = new List<ExcelCellIssue>();
        var request = start with { Code = row[CodeColumn] };
        if (row.Has(KindColumn))
        {
            BeltKind? kind = SearchText.Fold(row[KindColumn]).Replace("-", string.Empty, StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal) switch
            {
                "KLASIK" => BeltKind.Classic,
                "DAR" => BeltKind.Narrow,
                "TRIGER" => BeltKind.Timing,
                "POLYV" => BeltKind.PolyV,
                _ => null,
            };
            if (kind is null)
            {
                issues.Add(new(KindColumn, $"Tür Klasik, Dar, Triger ya da Poly-V olmalı: '{row[KindColumn]}'."));
            }
            else
            {
                request = request with { Kind = kind.Value };
            }
        }
        else if (isNew)
        {
            issues.Add(new(KindColumn, "Yeni profilde tür gerekli (Klasik, Dar, Triger ya da Poly-V)."));
        }

        if (row.Has(StructureColumn))
        {
            BeltStructure? structure = SearchText.Fold(row[StructureColumn]) switch
            {
                "DUZ" => BeltStructure.Plain,
                "DISLI" => BeltStructure.Cogged,
                _ => null,
            };
            if (structure is null)
            {
                issues.Add(new(StructureColumn, $"Yapı Düz ya da Dişli olmalı: '{row[StructureColumn]}'."));
            }
            else
            {
                request = request with { Structure = structure };
            }
        }

        if (row.Has(LengthTypeColumn))
        {
            if (Enum.TryParse<BeltLengthType>(row[LengthTypeColumn], ignoreCase: true, out var type) && Enum.IsDefined(type)
                && !int.TryParse(row[LengthTypeColumn], NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            {
                request = request with { DefaultLengthType = type };
            }
            else
            {
                issues.Add(new(LengthTypeColumn, $"Uzunluk tipi Li, Lw ya da La olmalı: '{row[LengthTypeColumn]}'."));
            }
        }

        request = Number(row, WidthColumn, request, (r, v) => r with { TopWidthMm = v }, issues);
        request = Number(row, HeightColumn, request, (r, v) => r with { HeightMm = v }, issues);
        request = Number(row, EffectiveColumn, request, (r, v) => r with { EffectiveOffsetMm = v }, issues);
        request = Number(row, OuterColumn, request, (r, v) => r with { OuterOffsetMm = v }, issues);
        if (row.Has(NoteColumn))
        {
            request = request with { Note = row[NoteColumn] };
        }

        if (row.Has(ActiveColumn))
        {
            if (ExcelValue.TryBoolean(row[ActiveColumn], out var active, out var error))
            {
                request = request with { IsActive = active };
            }
            else
            {
                issues.Add(new(ActiveColumn, error));
            }
        }
        else if (isNew)
        {
            request = request with { IsActive = true };
        }

        if (row.Has(EquivalentsColumn))
        {
            var ids = new List<Guid>();
            foreach (var code in ExcelValue.List(row[EquivalentsColumn]))
            {
                var canonical = CodeNormalizer.Normalize(code);
                if (known.ByCode.TryGetValue(canonical, out var other))
                {
                    ids.Add(other.Id);
                }
                else if (known.NewIds.TryGetValue(canonical, out var pending))
                {
                    ids.Add(pending);
                }
                else
                {
                    issues.Add(new(EquivalentsColumn, $"Eş profil bulunamadı: '{code}' (Kayış Profilleri\x27nde ya da bu dosyada yok)."));
                }
            }

            request = request with { EquivalentProfileIds = ids };
        }

        return (request, issues);
    }

    private static SaveBeltProfileRequest Number(
        ExcelRow row, string column, SaveBeltProfileRequest request, Func<SaveBeltProfileRequest, decimal, SaveBeltProfileRequest> set, List<ExcelCellIssue> issues)
    {
        if (!row.Has(column))
        {
            return request;
        }

        if (ExcelValue.TryDecimal(row, column, out var value, out var error))
        {
            return set(request, value);
        }

        issues.Add(new(column, error));
        return request;
    }

    private static bool Same(SaveBeltProfileRequest a, SaveBeltProfileRequest b) =>
        CodeNormalizer.Normalize(a.Code) == CodeNormalizer.Normalize(b.Code) && a.Code.Trim() == b.Code.Trim()
        && a.Kind == b.Kind && a.Structure == b.Structure && a.TopWidthMm == b.TopWidthMm && a.HeightMm == b.HeightMm
        && a.DefaultLengthType == b.DefaultLengthType && a.EffectiveOffsetMm == b.EffectiveOffsetMm && a.OuterOffsetMm == b.OuterOffsetMm
        && a.IsActive == b.IsActive && (a.Note?.Trim() ?? string.Empty) == (b.Note?.Trim() ?? string.Empty)
        && (a.EquivalentProfileIds ?? []).ToHashSet().SetEquals(b.EquivalentProfileIds ?? []);

    private static string ColumnOf(string field) => field switch
    {
        "kind" => KindColumn,
        "structure" => StructureColumn,
        "topWidthMm" => WidthColumn,
        "heightMm" => HeightColumn,
        "defaultLengthType" => LengthTypeColumn,
        "effectiveOffsetMm" => EffectiveColumn,
        "outerOffsetMm" => OuterColumn,
        "note" => NoteColumn,
        "equivalentProfileIds" => EquivalentsColumn,
        _ => CodeColumn,
    };
}
