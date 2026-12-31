using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Catalog.Writing;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Excel;

/// <summary>Finds the cards a file names, by İç kod or by Marka and Tam kod; loaded once per part.</summary>
internal sealed class ExcelCards(CatalogDbContext db, ProductWriter writer, CatalogNames names)
{
    private Dictionary<string, Guid> byInternalCode = new(StringComparer.Ordinal);
    private IReadOnlyDictionary<(Guid BrandId, string Normalized), Guid> byKey = new Dictionary<(Guid, string), Guid>();

    public async Task LoadAsync(IEnumerable<(string InternalCode, string Brand, string Designation)> references, CancellationToken cancellationToken)
    {
        var list = references.ToList();
        var codes = list.Where(r => r.InternalCode.Length > 0).Select(r => ExcelValue.Upper(r.InternalCode)).Distinct().ToList();
        byInternalCode = new(StringComparer.Ordinal);
        foreach (var chunk in codes.Chunk(1000))
        {
            foreach (var (code, id) in await db.Products.AsNoTracking().Where(p => chunk.Contains(p.InternalCode))
                .Select(p => new { p.InternalCode, p.Id }).ToDictionaryAsync(p => p.InternalCode, p => p.Id, cancellationToken))
            {
                byInternalCode[code] = id;
            }
        }

        var keys = list.Where(r => r.InternalCode.Length == 0 && names.Brand(r.Brand).Brand is not null)
            .Select(r => (names.Brand(r.Brand).Brand!.Id, CodeNormalizer.Normalize(r.Designation)));
        byKey = await writer.FindByKeysAsync(keys, cancellationToken);
    }

    /// <summary>The card the three cells name, or null with the issue added.</summary>
    public Guid? Find(ExcelRow row, string internalCodeColumn, string brandColumn, string designationColumn, List<ExcelCellIssue> issues)
    {
        if (row.Has(internalCodeColumn))
        {
            if (byInternalCode.TryGetValue(ExcelValue.Upper(row[internalCodeColumn]), out var id))
            {
                return id;
            }

            issues.Add(new(internalCodeColumn, $"Kart bulunamadı: '{row[internalCodeColumn]}'."));
            return null;
        }

        if (!row.Has(brandColumn) || !row.Has(designationColumn))
        {
            issues.Add(new(internalCodeColumn, $"Kart için {internalCodeColumn} ya da {brandColumn} ve {designationColumn} yazın."));
            return null;
        }

        var (brand, problem) = names.Brand(row[brandColumn]);
        if (brand is null)
        {
            issues.Add(new(brandColumn, problem ?? CatalogNames.NotFound("Marka", row[brandColumn], "Tanımlar › Markalar'a")));
            return null;
        }

        if (byKey.TryGetValue((brand.Id, CodeNormalizer.Normalize(row[designationColumn])), out var found))
        {
            return found;
        }

        issues.Add(new(designationColumn, $"Kart bulunamadı: {row[brandColumn]} {row[designationColumn]}."));
        return null;
    }
}

/// <summary>
/// The "Kart istisnaları" Excel template (issue 13). Each card by İç kod or by Marka + Tam kod; natural key the two cards
/// in either order; the rules are <see cref="EquivalenceExceptionRules.ApplyOverride"/>. As on the screen, an exception
/// is read when a card's equivalents are asked for, so it raises no equivalence version.
/// </summary>
internal sealed class EquivalenceOverrideImportTemplate(CatalogDbContext db, ProductWriter writer, ICompanyDirectory company, ICatalogChangeFeed feed) : IImportTemplate
{
    public const string AInternalCodeColumn = "Kart A İç kod";
    public const string ABrandColumn = "Kart A Marka";
    public const string ADesignationColumn = "Kart A Tam kod";
    public const string BInternalCodeColumn = "Kart B İç kod";
    public const string BBrandColumn = "Kart B Marka";
    public const string BDesignationColumn = "Kart B Tam kod";
    public const string KindColumn = "Tür";
    public const string NoteColumn = "Not";

    public string Key => "kart-istisnalari";

    public string Title => "Kart istisnaları";

    public IReadOnlyList<ExcelColumn> Columns { get; } =
    [
        new(AInternalCodeColumn, ExcelColumnKind.Code, IsKey: true, Description: "Birinci kartın iç kodu; boşsa Marka + Tam kod.", Example: "RUL-000001"),
        new(ABrandColumn, IsKey: true, Description: "Birinci kartın markası (iç kod boşsa).", Example: ""),
        new(ADesignationColumn, ExcelColumnKind.Code, IsKey: true, Description: "Birinci kartın tam kodu (iç kod boşsa).", Example: ""),
        new(BInternalCodeColumn, ExcelColumnKind.Code, IsKey: true, Description: "İkinci kartın iç kodu; boşsa Marka + Tam kod.", Example: "RUL-000002"),
        new(BBrandColumn, IsKey: true, Description: "İkinci kartın markası (iç kod boşsa).", Example: ""),
        new(BDesignationColumn, ExcelColumnKind.Code, IsKey: true, Description: "İkinci kartın tam kodu (iç kod boşsa).", Example: ""),
        new(KindColumn, Description: "Eş yap, Eş yapma ya da Koşullu; yeni kayıtta zorunlu.", Example: "Eş yap"),
        new(NoteColumn, Description: "Not.", Example: ""),
    ];

    public string ImportPermission => CatalogPermissions.EquivalenceExceptionsImport;

    public string? ExportPermission => CatalogPermissions.EquivalenceExceptionsExport;

    public string? ExportKey => "kart-istisnalari";

    public int BatchSize => ExcelLimits.MaxRows;

    public static EquivalenceOverrideKind? Kind(string text) => SearchText.Fold(text) switch
    {
        "ES YAP" or "ESDEGER" or "ES" => EquivalenceOverrideKind.Equivalent,
        "ES YAPMA" or "DEGIL" or "ES DEGIL" => EquivalenceOverrideKind.NotEquivalent,
        "KOSULLU" => EquivalenceOverrideKind.Conditional,
        _ => null,
    };

    public static string KindText(EquivalenceOverrideKind kind) => kind switch
    {
        EquivalenceOverrideKind.Equivalent => "Eş yap",
        EquivalenceOverrideKind.NotEquivalent => "Eş yapma",
        _ => "Koşullu",
    };

    public Task<IReadOnlyList<ImportOutcome>> ValidateAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken) =>
        RunAsync(part, context, write: false, cancellationToken);

    public Task<IReadOnlyList<ImportOutcome>> ApplyAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken) =>
        RunAsync(part, context, write: true, cancellationToken);

    public Task WrittenAsync(ImportContext context, int written, CancellationToken cancellationToken) => feed.DefinitionsChangedAsync();

    private async Task<IReadOnlyList<ImportOutcome>> RunAsync(IReadOnlyList<ExcelRow> part, ImportContext context, bool write, CancellationToken cancellationToken)
    {
        var cards = new ExcelCards(db, writer, await CatalogNames.LoadAsync(db, cancellationToken));
        await cards.LoadAsync(part.SelectMany(r => new[]
        {
            (r[AInternalCodeColumn], r[ABrandColumn], r[ADesignationColumn]),
            (r[BInternalCodeColumn], r[BBrandColumn], r[BDesignationColumn]),
        }), cancellationToken);
        var pairs = write ? db.EquivalenceOverrides : db.EquivalenceOverrides.AsNoTracking();
        var existing = (await pairs.ToListAsync(cancellationToken)).ToDictionary(o => (o.ProductAId, o.ProductBId));
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var outcomes = new List<ImportOutcome>();
        foreach (var row in part)
        {
            var issues = new List<ExcelCellIssue>();
            var a = cards.Find(row, AInternalCodeColumn, ABrandColumn, ADesignationColumn, issues);
            var b = cards.Find(row, BInternalCodeColumn, BBrandColumn, BDesignationColumn, issues);
            EquivalenceOverrideKind? kind = null;
            if (row.Has(KindColumn) && (kind = Kind(row[KindColumn])) is null)
            {
                issues.Add(new(KindColumn, $"Tür Eş yap, Eş yapma ya da Koşullu olmalı: '{row[KindColumn]}'."));
            }

            if (issues.Count > 0)
            {
                outcomes.Add(ImportOutcome.Invalid(issues));
                continue;
            }

            var key = EquivalenceExceptionRules.Ordered(a!.Value, b!.Value);
            if (a == b)
            {
                outcomes.Add(ImportOutcome.Invalid(BInternalCodeColumn, "Bir kart kendisiyle istisna olamaz."));
                continue;
            }

            if (!context.TryClaim($"{key.A}|{key.B}", row.Number, out var firstRow))
            {
                outcomes.Add(ImportOutcome.Invalid(BInternalCodeColumn, ImportContext.SameAs(firstRow)));
                continue;
            }

            existing.TryGetValue(key, out var pair);
            if (pair is not null && !context.Updates)
            {
                outcomes.Add(ImportOutcome.Unchanged);
                continue;
            }

            if (pair is null && kind is null)
            {
                outcomes.Add(ImportOutcome.Invalid(KindColumn, "Yeni kayıtta tür gerekli (Eş yap, Eş yapma ya da Koşullu)."));
                continue;
            }

            var request = new SaveEquivalenceOverrideRequest(a.Value, b.Value, kind ?? pair!.Kind, row.Has(NoteColumn) ? row[NoteColumn] : pair?.Note);
            var target = pair ?? new EquivalenceOverride { Id = Guid.CreateVersion7(), CompanyId = companyId };
            var before = (target.Kind, target.Note);
            if (EquivalenceExceptionRules.ApplyOverride(request, target, new HashSet<Guid> { a.Value, b.Value }) is { } problem)
            {
                outcomes.Add(ImportOutcome.Invalid(problem.Field == "note" ? NoteColumn : KindColumn, problem.Message));
                continue;
            }

            if (pair is not null && before == (target.Kind, target.Note))
            {
                outcomes.Add(ImportOutcome.Unchanged);
                continue;
            }

            if (pair is null && write)
            {
                db.EquivalenceOverrides.Add(target);
            }

            outcomes.Add(pair is null ? ImportOutcome.Create : ImportOutcome.Update);
        }

        if (!write || outcomes.Any(o => o.IsInvalid))
        {
            db.ChangeTracker.Clear();
            return outcomes;
        }

        var failure = await EquivalenceImport.SaveAsync(db, null!, [], cancellationToken);
        return failure is null ? outcomes : [.. outcomes.Select(_ => ImportOutcome.Invalid(BInternalCodeColumn, failure))];
    }
}

/// <summary>
/// The "Eşdeğer grupları" Excel template (issue 13). One row per membership: the group is opened at its first row (its
/// note the first filled Not cell), a card joins it. Natural key group name + member. Members are only added: a card
/// already in the group is unchanged and nobody leaves (that is done on the screen). The member rules are the screen's
/// (<see cref="EquivalenceExceptionRules"/>): a card of a category kept by hand, not in another group.
/// </summary>
internal sealed class EquivalenceGroupImportTemplate(CatalogDbContext db, EquivalenceSnapshots snapshots, ICompanyDirectory company, ICatalogChangeFeed feed) : IImportTemplate
{
    public const string GroupColumn = "Grup adı";
    public const string MemberColumn = "Üye (İç kod)";
    public const string NoteColumn = "Not";

    private const string GroupsMeanwhile = "Gruplardan biri denemeden sonra başka biri tarafından eklendi ya da değiştirildi; yeniden deneyin.";

    private const string MovedMeanwhile = "Kartlardan biri denemeden sonra başka bir gruba alındı; yeniden deneyin.";

    public string Key => "esdeger-gruplari";

    public string Title => "Eşdeğer grupları";

    public IReadOnlyList<ExcelColumn> Columns { get; } =
    [
        new(GroupColumn, Required: true, IsKey: true, Description: "Grup adı; yoksa açılır.", Example: "Pompa keçeleri"),
        new(MemberColumn, ExcelColumnKind.Code, Required: true, IsKey: true, Description: "Gruba girecek kartın iç kodu (Elle kategorideki bir kart).", Example: "KEC-000001"),
        new(NoteColumn, Description: "Grubun notu; grubun ilk dolu Not hücresi kullanılır.", Example: ""),
    ];

    public string ImportPermission => CatalogPermissions.EquivalenceExceptionsImport;

    public string? ExportPermission => CatalogPermissions.EquivalenceExceptionsExport;

    public string? ExportKey => "esdeger-gruplari";

    public int BatchSize => ExcelLimits.MaxRows;

    public IReadOnlyList<string> GuideNotes { get; } =
    [
        "Her satır bir üyeliktir; aynı grubun üyeleri alt alta yazılır.",
        "İçe aktarım gruba yalnız üye ekler; üye çıkarmak ekrandan yapılır.",
    ];

    public Task<IReadOnlyList<ImportOutcome>> ValidateAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken) =>
        RunAsync(part, context, write: false, cancellationToken);

    public Task<IReadOnlyList<ImportOutcome>> ApplyAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken) =>
        RunAsync(part, context, write: true, cancellationToken);

    public Task WrittenAsync(ImportContext context, int written, CancellationToken cancellationToken) => feed.DefinitionsChangedAsync();

    private sealed class GroupPlan(EquivalenceGroup group, bool isNew, int memberCount)
    {
        public EquivalenceGroup Group { get; } = group;

        public bool IsNew { get; } = isNew;

        public int MemberCount { get; set; } = memberCount;

        public bool NoteSeen { get; set; }

        public bool NoteChanged { get; set; }

        public List<Guid> Joining { get; } = [];
    }

    private async Task<IReadOnlyList<ImportOutcome>> RunAsync(IReadOnlyList<ExcelRow> part, ImportContext context, bool write, CancellationToken cancellationToken)
    {
        var groups = (await (write ? db.EquivalenceGroups : db.EquivalenceGroups.AsNoTracking()).ToListAsync(cancellationToken))
            .ToDictionary(g => g.NameSearchKey, StringComparer.Ordinal);
        var counts = await db.Products.AsNoTracking().Where(p => p.EquivalenceGroupId != null)
            .GroupBy(p => p.EquivalenceGroupId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        var codes = part.Select(r => ExcelValue.Upper(r[MemberColumn])).Where(c => c.Length > 0).Distinct().ToList();
        var cards = new Dictionary<string, (Guid Id, string InternalCode, Guid CategoryId, Guid? GroupId)>(StringComparer.Ordinal);
        foreach (var chunk in codes.Chunk(1000))
        {
            foreach (var card in await db.Products.AsNoTracking().Where(p => chunk.Contains(p.InternalCode))
                .Select(p => new { p.Id, p.InternalCode, p.CategoryId, p.EquivalenceGroupId }).ToListAsync(cancellationToken))
            {
                cards[card.InternalCode] = (card.Id, card.InternalCode, card.CategoryId, card.EquivalenceGroupId);
            }
        }

        var groupNames = groups.Values.ToDictionary(g => g.Id, g => g.Name);
        var dictionary = await snapshots.GetAsync(db, null, null, cancellationToken);
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var plans = new Dictionary<string, GroupPlan>(StringComparer.Ordinal);
        var joined = new Dictionary<Guid, (string GroupKey, int Row)>();
        var outcomes = new List<ImportOutcome>();
        foreach (var row in part)
        {
            var name = DefinitionRules.Text(row[GroupColumn], EquivalenceRules.GroupNameLength);
            if (name is null)
            {
                outcomes.Add(ImportOutcome.Invalid(GroupColumn, $"Grup adı gerekli ve en fazla {EquivalenceRules.GroupNameLength} karakter olabilir."));
                continue;
            }

            var (note, noteProblem) = EquivalenceTableRules.Note(row[NoteColumn]);
            if (noteProblem is not null)
            {
                outcomes.Add(ImportOutcome.Invalid(NoteColumn, noteProblem));
                continue;
            }

            if (!cards.TryGetValue(ExcelValue.Upper(row[MemberColumn]), out var card))
            {
                outcomes.Add(ImportOutcome.Invalid(MemberColumn, $"Kart bulunamadı: '{row[MemberColumn]}'."));
                continue;
            }

            var groupKey = SearchText.Fold(name, EquivalenceRules.GroupNameLength);
            if (!plans.TryGetValue(groupKey, out var plan))
            {
                plan = groups.TryGetValue(groupKey, out var found)
                    ? new GroupPlan(found, false, counts.GetValueOrDefault(found.Id))
                    : new GroupPlan(new EquivalenceGroup { Id = Guid.CreateVersion7(), CompanyId = companyId, Name = name }, true, 0);
                plans[groupKey] = plan;
            }

            if (!context.TryClaim($"{groupKey}|{card.Id}", row.Number, out var firstRow))
            {
                outcomes.Add(ImportOutcome.Invalid(MemberColumn, ImportContext.SameAs(firstRow)));
                continue;
            }

            if (joined.TryGetValue(card.Id, out var other) && other.GroupKey != groupKey)
            {
                outcomes.Add(ImportOutcome.Invalid(MemberColumn, $"{card.InternalCode} kartı dosyada {other.Row}. satırda başka bir gruba yazılı; bir kart tek grupta olur."));
                continue;
            }

            if (!EquivalenceExceptionRules.MayJoin(dictionary, card.CategoryId))
            {
                outcomes.Add(ImportOutcome.Invalid(MemberColumn, EquivalenceExceptionRules.Automatic(card.InternalCode)));
                continue;
            }

            if (card.GroupId is { } current && current != plan.Group.Id)
            {
                outcomes.Add(ImportOutcome.Invalid(MemberColumn, EquivalenceExceptionRules.Elsewhere(card.InternalCode, groupNames.GetValueOrDefault(current, "?"))));
                continue;
            }

            joined[card.Id] = (groupKey, row.Number);
            var noteChange = false;
            if (!plan.NoteSeen && note is not null)
            {
                plan.NoteSeen = true;
                if ((plan.IsNew || context.Updates) && plan.Group.Note != note)
                {
                    plan.Group.Note = note;
                    plan.NoteChanged = noteChange = !plan.IsNew;
                }
            }

            if (card.GroupId == plan.Group.Id)
            {
                outcomes.Add(noteChange ? ImportOutcome.Update : ImportOutcome.Unchanged);
                continue;
            }

            if (plan.MemberCount >= EquivalenceRules.ListCount)
            {
                outcomes.Add(ImportOutcome.Invalid(MemberColumn, $"Bir grupta en çok {EquivalenceRules.ListCount} kart olabilir."));
                continue;
            }

            plan.MemberCount++;
            plan.Joining.Add(card.Id);
            outcomes.Add(ImportOutcome.Create);
        }

        if (!write || outcomes.Any(o => o.IsInvalid))
        {
            db.ChangeTracker.Clear();
            return outcomes;
        }

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            foreach (var id in plans.Values.Where(p => !p.IsNew).Select(p => p.Group.Id).Order())
            {
                if (!await EquivalenceExceptionEndpoints.HoldGroupAsync(id, db, cancellationToken))
                {
                    return [.. outcomes.Select(_ => ImportOutcome.Invalid(GroupColumn, GroupsMeanwhile))];
                }
            }

            foreach (var plan in plans.Values.Where(p => p.IsNew && p.Joining.Count > 0))
            {
                db.EquivalenceGroups.Add(plan.Group);
            }

            await db.SaveChangesAsync(cancellationToken);
            foreach (var plan in plans.Values.Where(p => p.Joining.Count > 0))
            {
                var id = plan.Group.Id;
                var affected = 0;
                foreach (var chunk in plan.Joining.Chunk(1000))
                {
                    affected += await db.Products.Where(p => chunk.Contains(p.Id) && (p.EquivalenceGroupId == null || p.EquivalenceGroupId == id))
                        .ExecuteUpdateAsync(s => s.SetProperty(p => p.EquivalenceGroupId, id), cancellationToken);
                }

                if (affected != plan.Joining.Count)
                {
                    // A card joined another group since the check: nothing is written, the transaction is not committed
                    // (fix round, engine M-5).
                    return [.. outcomes.Select(_ => ImportOutcome.Invalid(GroupColumn, MovedMeanwhile))];
                }
            }

            await transaction.CommitAsync(cancellationToken);
            return outcomes;
        }
        catch (DbUpdateException)
        {
            return [.. outcomes.Select(_ => ImportOutcome.Invalid(GroupColumn, GroupsMeanwhile))];
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }
}
