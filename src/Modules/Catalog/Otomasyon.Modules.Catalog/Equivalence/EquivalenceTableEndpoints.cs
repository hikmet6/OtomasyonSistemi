using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>
/// The tables beside the dictionary: class codes and class relations (Sınıf İlişkileri), base-code pairs and rules
/// (Ana Kod Eşleri). A class relation and a Koşullu pair are read at query time, so they change no key; a Tam pair
/// and a rule change keys and raise the version for their category subtree.
/// </summary>
internal static class EquivalenceTableEndpoints
{
    private static readonly ApiProblems.UniqueIndex DuplicateRelation =
        new("IX_EquivalenceClassRelations_CompanyId_ClassA_ClassB", "classB", "Bu iki sınıf arasında zaten bir ilişki var.");

    private static readonly ApiProblems.UniqueIndex DuplicateAlias =
        new("IX_BaseCodeAliases_CompanyId_CategoryId_FromCode", "fromCode", "Bu kategoride bu ana kod için zaten bir eş var.");

    private static readonly ApiProblems.UniqueIndex DuplicateRule =
        new("IX_BaseCodeRules_CompanyId_CategoryId_FromPattern", "fromPattern", "Bu kategoride bu desenle zaten bir kural var.");

    private const string StaleAliasMessage = "Ana kod eşi siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";

    private const string StaleRuleMessage = "Kural siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";

    private const string DeleteRaceMessage = "Kayıt silinirken başka biri tarafından değiştirildi; listeye bakıp yeniden deneyin.";

    public static void Map(IEndpointRouteBuilder api)
    {
        var equivalence = api.MapGroup("/equivalence");
        var view = PermissionPolicy.For(CatalogPermissions.EquivalenceView);
        var manage = PermissionPolicy.For(CatalogPermissions.EquivalenceManage);

        equivalence.MapGet("/classes", ClassesAsync).RequireAuthorization(view);

        equivalence.MapGet("/class-relations", RelationsAsync).RequireAuthorization(view);
        equivalence.MapPost("/class-relations", CreateRelationAsync).RequireAuthorization(manage);
        equivalence.MapDelete("/class-relations/{id:guid}", DeleteRelationAsync).RequireAuthorization(manage);

        equivalence.MapGet("/base-aliases", AliasesAsync).RequireAuthorization(view);
        equivalence.MapPost("/base-aliases", CreateAliasAsync).RequireAuthorization(manage);
        equivalence.MapPut("/base-aliases/{id:guid}", UpdateAliasAsync).RequireAuthorization(manage);
        equivalence.MapDelete("/base-aliases/{id:guid}", DeleteAliasAsync).RequireAuthorization(manage);

        equivalence.MapGet("/base-rules", RulesAsync).RequireAuthorization(view);
        equivalence.MapPost("/base-rules", CreateRuleAsync).RequireAuthorization(manage);
        equivalence.MapPut("/base-rules/{id:guid}", UpdateRuleAsync).RequireAuthorization(manage);
        equivalence.MapDelete("/base-rules/{id:guid}", DeleteRuleAsync).RequireAuthorization(manage);
    }

    /// <summary>The class codes the dictionary uses, with how many entries carry each (the class picker).</summary>
    private static async Task<IResult> ClassesAsync(CatalogDbContext db, CancellationToken cancellationToken)
    {
        var codes = await db.AffixDefinitions.AsNoTracking().Where(a => a.ClassCodes != "").Select(a => a.ClassCodes).ToListAsync(cancellationToken);
        return Results.Ok(codes.SelectMany(AffixDefinition.SplitClasses)
            .GroupBy(c => c, StringComparer.Ordinal)
            .Select(g => new EquivalenceClassInfo(g.Key, g.Count()))
            .OrderBy(c => c.Code, StringComparer.Ordinal)
            .ToList());
    }

    private static async Task<IResult> RelationsAsync(string? classCode, CatalogDbContext db, CancellationToken cancellationToken) =>
        Results.Ok(await RelationRowsAsync(classCode, db, EquivalenceRules.ListCount, cancellationToken));

    internal static async Task<List<ClassRelationSummary>> RelationRowsAsync(string? classCode, CatalogDbContext db, int limit, CancellationToken cancellationToken)
    {
        var rows = db.EquivalenceClassRelations.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(classCode))
        {
            var code = AffixRules.NormalizeClass(classCode);
            rows = rows.Where(r => r.ClassA == code || r.ClassB == code);
        }

        var list = await rows.OrderBy(r => r.ClassA).ThenBy(r => r.ClassB).Take(limit).ToListAsync(cancellationToken);
        return list.Select(r => new ClassRelationSummary(r.Id, r.ClassA, r.ClassB, r.Note)).ToList();
    }

    private static async Task<IResult> CreateRelationAsync(
        SaveClassRelationRequest request, CatalogDbContext db, ICompanyDirectory company, ICatalogChangeFeed feed, CancellationToken cancellationToken)
    {
        var used = (await db.AffixDefinitions.AsNoTracking().Select(d => d.ClassCodes).ToListAsync(cancellationToken))
            .SelectMany(AffixDefinition.SplitClasses).ToHashSet(StringComparer.Ordinal);
        var (low, high, note, field, message) = EquivalenceTableRules.Relation(request, used);
        if (field is not null)
        {
            return ApiProblems.Validation(field, message!);
        }

        var relation = new EquivalenceClassRelation
        {
            Id = Guid.CreateVersion7(),
            CompanyId = await company.GetCompanyIdAsync(cancellationToken),
            ClassA = low,
            ClassB = high,
            Note = note,
        };
        db.EquivalenceClassRelations.Add(relation);
        if (await ApiProblems.SaveUniqueAsync(db, cancellationToken, DuplicateRelation) is { } problem)
        {
            return problem;
        }

        await feed.DefinitionsChangedAsync();
        return Results.Created($"/api/equivalence/class-relations/{relation.Id}", new ClassRelationSummary(relation.Id, low, high, note));
    }

    private static async Task<IResult> DeleteRelationAsync(
        Guid id, CatalogDbContext db, EquivalenceSnapshots snapshots, ICatalogChangeFeed feed, CancellationToken cancellationToken)
    {
        if (await db.EquivalenceClassRelations.Where(r => r.Id == id).ExecuteDeleteAsync(cancellationToken) == 0)
        {
            return Results.NotFound();
        }

        // A bulk delete passes no SaveChanges interceptor.
        snapshots.Invalidate();

        await feed.DefinitionsChangedAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> AliasesAsync(Guid? categoryId, string? q, BaseCodeAliasKind? kind, CatalogDbContext db, CancellationToken cancellationToken) =>
        Results.Ok(await AliasRowsAsync(categoryId, q, kind, db, EquivalenceRules.ListCount, cancellationToken));

    internal static async Task<List<BaseCodeAliasSummary>> AliasRowsAsync(
        Guid? categoryId, string? q, BaseCodeAliasKind? kind, CatalogDbContext db, int limit, CancellationToken cancellationToken)
    {
        var rows = db.BaseCodeAliases.AsNoTracking();
        if (categoryId is { } category)
        {
            rows = rows.Where(a => a.CategoryId == category);
        }

        if (kind is { } k)
        {
            rows = rows.Where(a => a.Kind == k);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var code = CodeNormalizer.Normalize(q);
            rows = rows.Where(a => a.FromCode.Contains(code) || a.ToCode.Contains(code));
        }

        var list = await rows.OrderBy(a => a.FromCode).Take(limit).ToListAsync(cancellationToken);
        return await AliasSummariesAsync(list, db, cancellationToken);
    }

    private static async Task<IResult> CreateAliasAsync(
        SaveBaseCodeAliasRequest request, CatalogDbContext db, EquivalenceVersions versions, ICompanyDirectory company, ICatalogChangeFeed feed,
        CancellationToken cancellationToken)
    {
        var alias = new BaseCodeAlias { Id = Guid.CreateVersion7() };
        if (await ApplyAliasAsync(request, alias, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        alias.CompanyId = await company.GetCompanyIdAsync(cancellationToken);
        db.BaseCodeAliases.Add(alias);
        return await SaveAliasAsync(alias, null, db, versions, feed, cancellationToken)
            ?? Results.Created($"/api/equivalence/base-aliases/{alias.Id}", (await AliasSummariesAsync([alias], db, cancellationToken))[0]);
    }

    private static async Task<IResult> UpdateAliasAsync(
        Guid id, SaveBaseCodeAliasRequest request, CatalogDbContext db, EquivalenceVersions versions, ICatalogChangeFeed feed, CancellationToken cancellationToken)
    {
        var alias = await db.BaseCodeAliases.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (alias is null)
        {
            return Results.NotFound();
        }

        if (RowVersions.IsStale(request.RowVersion, alias.RowVersion))
        {
            return ApiProblems.Conflict(StaleAliasMessage);
        }

        var before = (alias.CategoryId, alias.Kind);
        if (await ApplyAliasAsync(request, alias, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        return await UnlessChangedAsync(() => SaveAliasAsync(alias, before, db, versions, feed, cancellationToken), StaleAliasMessage)
            ?? Results.Ok((await AliasSummariesAsync([alias], db, cancellationToken))[0]);
    }

    private static async Task<IResult> DeleteAliasAsync(
        Guid id, CatalogDbContext db, EquivalenceVersions versions, ICatalogChangeFeed feed, CancellationToken cancellationToken)
    {
        var alias = await db.BaseCodeAliases.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (alias is null)
        {
            return Results.NotFound();
        }

        db.BaseCodeAliases.Remove(alias);
        return await UnlessChangedAsync(() => SaveAliasAsync(alias, null, db, versions, feed, cancellationToken), DeleteRaceMessage) ?? Results.NoContent();
    }

    /// <summary>Another request changed or deleted the row between the check and the save: nothing is written, and the caller is told.</summary>
    private static async Task<IResult?> UnlessChangedAsync(Func<Task<IResult?>> save, string message)
    {
        try
        {
            return await save();
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblems.Conflict(message);
        }
    }

    /// <summary>A Tam pair (before or after) changes keys: the version is raised for the categories involved; a Koşullu one does not.</summary>
    private static async Task<IResult?> SaveAliasAsync(
        BaseCodeAlias alias, (Guid CategoryId, BaseCodeAliasKind Kind)? before, CatalogDbContext db, EquivalenceVersions versions, ICatalogChangeFeed feed,
        CancellationToken cancellationToken)
    {
        var scope = new List<EquivalenceScope>();
        if (alias.Kind == BaseCodeAliasKind.Full)
        {
            scope.Add(new(alias.CategoryId, null));
        }

        if (before is { Kind: BaseCodeAliasKind.Full } old && !scope.Contains(new(old.CategoryId, null)))
        {
            scope.Add(new(old.CategoryId, null));
        }

        Task<IResult?> Save() => ApiProblems.SaveUniqueAsync(db, cancellationToken, DuplicateAlias);
        if (scope.Count > 0)
        {
            return await versions.SaveAndRaiseAsync(Save, scope, cancellationToken);
        }

        var problem = await Save();
        if (problem is null)
        {
            await feed.DefinitionsChangedAsync();
        }

        return problem;
    }

    /// <summary>Checks a pair: both codes normalized and different, no chain with another pair of the category, a Koşullu pair once either way.</summary>
    private static async Task<IResult?> ApplyAliasAsync(SaveBaseCodeAliasRequest request, BaseCodeAlias alias, CatalogDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Categories.AnyAsync(c => c.Id == request.CategoryId, cancellationToken))
        {
            return ApiProblems.Validation("categoryId", "Kategori bulunamadı.");
        }

        var others = await db.BaseCodeAliases.AsNoTracking()
            .Where(a => a.CategoryId == request.CategoryId && a.Id != alias.Id)
            .Select(a => new { a.FromCode, a.ToCode })
            .ToListAsync(cancellationToken);
        var (from, to, note, field, message) = EquivalenceTableRules.Alias(request, others.Select(o => (o.FromCode, o.ToCode)));
        if (field is not null)
        {
            return ApiProblems.Validation(field, message!);
        }

        alias.CategoryId = request.CategoryId;
        alias.FromCode = from;
        alias.ToCode = to;
        alias.Kind = request.Kind;
        alias.Note = note;
        return null;
    }

    private static async Task<IResult> RulesAsync(Guid? categoryId, string? q, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var rows = db.CodeRules.AsNoTracking();
        if (categoryId is { } category)
        {
            rows = rows.Where(r => r.CategoryId == category);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            // As it is written: the # of a pattern is a part of it.
            var pattern = q.Trim().ToUpperInvariant();
            rows = rows.Where(r => r.FromPattern.Contains(pattern) || r.ToPattern.Contains(pattern));
        }

        var list = await rows.OrderBy(r => r.FromPattern).Take(EquivalenceRules.ListCount).ToListAsync(cancellationToken);
        return Results.Ok(await RuleSummariesAsync(list, db, cancellationToken));
    }

    private static async Task<IResult> CreateRuleAsync(
        SaveBaseCodeRuleRequest request, CatalogDbContext db, EquivalenceVersions versions, ICompanyDirectory company, CancellationToken cancellationToken)
    {
        var rule = new BaseCodeRule { Id = Guid.CreateVersion7() };
        if (await ApplyRuleAsync(request, rule, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        rule.CompanyId = await company.GetCompanyIdAsync(cancellationToken);
        db.CodeRules.Add(rule);
        return await versions.SaveAndRaiseAsync(() => ApiProblems.SaveUniqueAsync(db, cancellationToken, DuplicateRule), [new(rule.CategoryId, null)], cancellationToken)
            ?? Results.Created($"/api/equivalence/base-rules/{rule.Id}", (await RuleSummariesAsync([rule], db, cancellationToken))[0]);
    }

    private static async Task<IResult> UpdateRuleAsync(
        Guid id, SaveBaseCodeRuleRequest request, CatalogDbContext db, EquivalenceVersions versions, CancellationToken cancellationToken)
    {
        var rule = await db.CodeRules.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (rule is null)
        {
            return Results.NotFound();
        }

        if (RowVersions.IsStale(request.RowVersion, rule.RowVersion))
        {
            return ApiProblems.Conflict(StaleRuleMessage);
        }

        var before = rule.CategoryId;
        if (await ApplyRuleAsync(request, rule, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        EquivalenceScope[] scope = before == rule.CategoryId ? [new(before, null)] : [new(before, null), new(rule.CategoryId, null)];
        return await UnlessChangedAsync(
                () => versions.SaveAndRaiseAsync(() => ApiProblems.SaveUniqueAsync(db, cancellationToken, DuplicateRule), scope, cancellationToken), StaleRuleMessage)
            ?? Results.Ok((await RuleSummariesAsync([rule], db, cancellationToken))[0]);
    }

    private static async Task<IResult> DeleteRuleAsync(Guid id, CatalogDbContext db, EquivalenceVersions versions, CancellationToken cancellationToken)
    {
        var rule = await db.CodeRules.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (rule is null)
        {
            return Results.NotFound();
        }

        db.CodeRules.Remove(rule);
        return await UnlessChangedAsync(
                () => versions.SaveAndRaiseAsync(() => ApiProblems.SaveUniqueAsync(db, cancellationToken), [new(rule.CategoryId, null)], cancellationToken), DeleteRaceMessage)
            ?? Results.NoContent();
    }

    private static async Task<IResult?> ApplyRuleAsync(SaveBaseCodeRuleRequest request, BaseCodeRule rule, CatalogDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Categories.AnyAsync(c => c.Id == request.CategoryId, cancellationToken))
        {
            return ApiProblems.Validation("categoryId", "Kategori bulunamadı.");
        }

        var from = CodeNormalizer.Normalize(request.FromPattern);
        var to = CodeNormalizer.Normalize(request.ToPattern);
        if (from.Length == 0 || from.Length > EquivalenceRules.PatternLength)
        {
            return ApiProblems.Validation("fromPattern", $"Desen gerekli ve en fazla {EquivalenceRules.PatternLength} karakter olabilir.");
        }

        if (to.Length == 0 || to.Length > EquivalenceRules.PatternLength)
        {
            return ApiProblems.Validation("toPattern", $"Desen gerekli ve en fazla {EquivalenceRules.PatternLength} karakter olabilir.");
        }

        if (!BaseCodeResolver.IsValidRule(from, to))
        {
            return ApiProblems.Validation("toPattern", "İki desende de aynı sayıda # (bir rakam) olmalı ve desenler farklı olmalı (ör. 68## → 618##).");
        }

        var note = Note(request.Note, out var noteProblem);
        if (noteProblem is not null)
        {
            return noteProblem;
        }

        rule.CategoryId = request.CategoryId;
        rule.FromPattern = from;
        rule.ToPattern = to;
        rule.Note = note;
        return null;
    }

    internal static string? Note(string? text, out IResult? problem)
    {
        var note = text?.Trim();
        problem = note?.Length > EquivalenceRules.NoteLength
            ? ApiProblems.Validation("note", $"Not en fazla {EquivalenceRules.NoteLength} karakter olabilir.")
            : null;
        return string.IsNullOrEmpty(note) ? null : note;
    }

    private static async Task<List<BaseCodeAliasSummary>> AliasSummariesAsync(IReadOnlyList<BaseCodeAlias> aliases, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var names = await CategoryNamesAsync(aliases.Select(a => a.CategoryId), db, cancellationToken);
        return [.. aliases.Select(a => new BaseCodeAliasSummary(a.Id, a.CategoryId, names.GetValueOrDefault(a.CategoryId, string.Empty), a.FromCode, a.ToCode, a.Kind, a.Note, a.RowVersion))];
    }

    private static async Task<List<BaseCodeRuleSummary>> RuleSummariesAsync(IReadOnlyList<BaseCodeRule> rules, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var names = await CategoryNamesAsync(rules.Select(r => r.CategoryId), db, cancellationToken);
        return [.. rules.Select(r => new BaseCodeRuleSummary(r.Id, r.CategoryId, names.GetValueOrDefault(r.CategoryId, string.Empty), r.FromPattern, r.ToPattern, r.Note, r.RowVersion))];
    }

    private static async Task<Dictionary<Guid, string>> CategoryNamesAsync(IEnumerable<Guid> ids, CatalogDbContext db, CancellationToken cancellationToken)
    {
        var list = ids.Distinct().ToList();
        return await db.Categories.AsNoTracking().Where(c => list.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
    }
}
