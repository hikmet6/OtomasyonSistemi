using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Catalog.Writing;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>
/// Loads the default dictionary (<see cref="EquivalenceDefaultFiles"/>) by hand, like the standard belt profiles: the
/// owner maps each group to a category, the missing subcategories are opened under it, and only the rows whose natural
/// key is missing are added (nothing is overwritten). A group without a category and a brand the system does not have
/// are skipped and reported; running it again after opening the brand adds the rest.
/// </summary>
internal sealed class EquivalenceDefaultsLoader(CatalogDbContext db, ICompanyDirectory company, EquivalenceVersions versions)
{
    private const string RaceMessage = "Varsayılanlar aynı anda başka bir istekle yüklendi; yeniden deneyin.";

    private const string OpenCategoriesMessage =
        "Bu yükleme yeni kategori açıyor ve kategori açma yetkiniz yok; grupları var olan kategorilere eşleyin ya da yöneticiden yüklemesini isteyin.";

    public static IReadOnlyList<EquivalenceDefaultGroup> Groups()
    {
        var categories = EquivalenceDefaultFiles.Categories();
        return [.. categories.Where(c => c.IsRoot).Select(root => new EquivalenceDefaultGroup(
            root.Key, root.Name, [.. categories.Where(c => !c.IsRoot && c.Group == root.Key).Select(c => c.Name)]))];
    }

    /// <param name="mayOpenCategories">Whether the caller holds Definitions.Manage: opening categories needs it, as on the
    /// Kategoriler screen (review 07 I5).</param>
    public async Task<WriteResult<LoadEquivalenceDefaultsResult>> LoadAsync(
        LoadEquivalenceDefaultsRequest request, bool mayOpenCategories, CancellationToken cancellationToken)
    {
        var files = EquivalenceDefaultFiles.Categories();
        var mapping = request.Categories ?? new Dictionary<string, Guid>();
        if (mapping.Keys.FirstOrDefault(k => !files.Any(c => c.IsRoot && c.Key == k)) is { } unknown)
        {
            return WriteError.Invalid("categories", $"Bilinmeyen grup: {unknown}. Gruplar: {string.Join(", ", files.Where(c => c.IsRoot).Select(c => c.Key))}.");
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var categories = await db.Categories.ToListAsync(cancellationToken);
        foreach (var (key, id) in mapping)
        {
            if (!categories.Any(c => c.Id == id))
            {
                return WriteError.Invalid($"categories.{key}", $"{key} grubu için seçilen kategori bulunamadı.");
            }
        }

        var skipped = new List<SkippedDefault>();
        var resolved = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var prefixes = categories.Select(c => c.CodePrefix).ToHashSet(StringComparer.Ordinal);
        var categoriesAdded = 0;
        foreach (var root in files.Where(c => c.IsRoot))
        {
            if (mapping.TryGetValue(root.Key, out var id))
            {
                resolved[root.Key] = id;
            }
            else if (request.CreateMissingRoots)
            {
                // A root of that name opened before is used again, so a second run adds nothing (review 07 M3).
                var folded = SearchText.Fold(root.Name, DefinitionRules.NameLength);
                if (categories.FirstOrDefault(c => c.ParentId is null && c.NameSearchKey == folded) is { } existing)
                {
                    resolved[root.Key] = existing.Id;
                }
                else
                {
                    resolved[root.Key] = Open(root, null, companyId, categories, prefixes).Id;
                    categoriesAdded++;
                }
            }
            else
            {
                skipped.Add(new SkippedDefault(root.Key, root.Name, "Gruba kategori seçilmedi; grubun alt kategorileri ve satırları yüklenmedi."));
                continue;
            }

            var parent = categories.Single(c => c.Id == resolved[root.Key]);
            foreach (var sub in files.Where(c => !c.IsRoot && c.Group == root.Key))
            {
                var folded = SearchText.Fold(sub.Name, DefinitionRules.NameLength);
                if (categories.FirstOrDefault(c => c.ParentId == parent.Id && c.NameSearchKey == folded) is { } existing)
                {
                    resolved[sub.Key] = existing.Id;
                }
                else
                {
                    resolved[sub.Key] = Open(sub with { Scheme = parent.CodeScheme }, parent.Id, companyId, categories, prefixes).Id;
                    categoriesAdded++;
                }
            }
        }

        if (categoriesAdded > 0 && !mayOpenCategories)
        {
            return WriteError.Forbidden(OpenCategoriesMessage);
        }

        var brands = (await db.Brands.AsNoTracking().ToListAsync(cancellationToken)).ToDictionary(b => b.NameSearchKey, b => b.Id);
        var affixesAdded = AddAffixes(resolved, brands, companyId, skipped);
        var (relationsAdded, rulesAdded, aliasesAdded) = await AddRelationsAsync(resolved, companyId, skipped, cancellationToken);

        var result = new LoadEquivalenceDefaultsResult(categoriesAdded, affixesAdded, relationsAdded, rulesAdded, aliasesAdded, skipped);
        if (categoriesAdded + affixesAdded + relationsAdded + rulesAdded + aliasesAdded == 0)
        {
            return result;
        }

        try
        {
            // New categories and class relations change no key; dictionary rows, rules and aliases can change any.
            if (affixesAdded + rulesAdded + aliasesAdded == 0)
            {
                await db.SaveChangesAsync(cancellationToken);
                return result;
            }

            var problem = await versions.SaveAndRaiseAsync<WriteError>(
                async () =>
                {
                    await db.SaveChangesAsync(cancellationToken);
                    return null;
                },
                null,
                cancellationToken);
            return problem is null ? result : problem;
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            // Only a unique index means another run loaded the same rows first (review 07 M4); anything else is a fault.
            return WriteError.Conflict(RaceMessage);
        }
    }

    /// <summary>Opens a category with its counter row; a prefix already taken gets a number (RSB → RSB1).</summary>
    private Category Open(DefaultCategoryRow row, Guid? parentId, Guid companyId, List<Category> categories, HashSet<string> prefixes)
    {
        var prefix = row.Prefix;
        for (var n = 1; prefixes.Contains(prefix); n++)
        {
            var number = n.ToString(CultureInfo.InvariantCulture);
            prefix = row.Prefix[..Math.Min(row.Prefix.Length, CategoryRules.PrefixMaxLength - number.Length)] + number;
        }

        var category = new Category
        {
            Id = Guid.CreateVersion7(),
            CompanyId = companyId,
            ParentId = parentId,
            Name = row.Name,
            CodePrefix = prefix,
            CodeScheme = row.Scheme,
        };
        db.Categories.Add(category);
        db.CategoryCounters.Add(new CategoryCounter { CategoryId = category.Id });
        categories.Add(category);
        prefixes.Add(prefix);
        return category;
    }

    private int AddAffixes(
        Dictionary<string, Guid> resolved, Dictionary<string, Guid> brands, Guid companyId, List<SkippedDefault> skipped)
    {
        HashSet<(Guid, AffixPosition, string, Guid?)> keys = [.. db.AffixDefinitions.AsNoTracking().Select(a => new { a.CategoryId, a.Position, a.Token, a.BrandId })
            .AsEnumerable().Select(a => (a.CategoryId, a.Position, a.Token, a.BrandId))];
        var added = 0;
        foreach (var row in EquivalenceDefaultFiles.Affixes())
        {
            if (!resolved.TryGetValue(row.Group, out var categoryId))
            {
                continue;
            }

            var checkedAffix = AffixRules.Check(row.Token, row.Position, row.Brands.Count > 0, row.Classes, row.Effect).Affix
                ?? throw new InvalidDataException($"Varsayılan sözlüğün {row.Line}. satırı kurala uymuyor.");
            foreach (var brandName in row.Brands.Count == 0 ? [null] : row.Brands.Select(b => (string?)b))
            {
                Guid? brandId = null;
                if (brandName is not null)
                {
                    if (!brands.TryGetValue(SearchText.Fold(brandName, DefinitionRules.NameLength), out var id))
                    {
                        skipped.Add(new SkippedDefault(row.Group, $"{row.Token} ({brandName})", $"{brandName} markası sistemde yok; marka açılınca yeniden yükleyin."));
                        continue;
                    }

                    brandId = id;
                }

                if (!keys.Add((categoryId, row.Position, checkedAffix.Token, brandId)))
                {
                    continue;
                }

                db.AffixDefinitions.Add(new AffixDefinition
                {
                    Id = Guid.CreateVersion7(),
                    CompanyId = companyId,
                    CategoryId = categoryId,
                    BrandId = brandId,
                    Token = checkedAffix.Token,
                    Position = row.Position,
                    ClassCodes = checkedAffix.ClassCodes,
                    Effect = row.Effect,
                    Description = row.Description,
                    Source = row.Source,
                });
                added++;
            }
        }

        return added;
    }

    private async Task<(int Relations, int Rules, int Aliases)> AddRelationsAsync(
        Dictionary<string, Guid> resolved, Guid companyId, List<SkippedDefault> skipped, CancellationToken cancellationToken)
    {
        var relations = await db.EquivalenceClassRelations.AsNoTracking().Select(r => new { r.ClassA, r.ClassB }).ToListAsync(cancellationToken);
        var rules = await db.CodeRules.AsNoTracking().Select(r => new { r.CategoryId, r.FromPattern }).ToListAsync(cancellationToken);
        var aliases = await db.BaseCodeAliases.AsNoTracking().Select(a => new { a.CategoryId, a.FromCode, a.ToCode }).ToListAsync(cancellationToken);
        var (relationCount, ruleCount, aliasCount) = (0, 0, 0);
        foreach (var row in EquivalenceDefaultFiles.Relations())
        {
            if (row.Kind == DefaultRelationKind.ClassRelation)
            {
                var (a, b) = string.CompareOrdinal(row.From, row.To) < 0 ? (row.From, row.To) : (row.To, row.From);
                if (!relations.Any(r => r.ClassA == a && r.ClassB == b))
                {
                    db.EquivalenceClassRelations.Add(new EquivalenceClassRelation { Id = Guid.CreateVersion7(), CompanyId = companyId, ClassA = a, ClassB = b });
                    relations.Add(new { ClassA = a, ClassB = b });
                    relationCount++;
                }

                continue;
            }

            if (row.Group is null || !resolved.TryGetValue(row.Group, out var categoryId))
            {
                if (row.Group is not null && !skipped.Any(s => s.Group == row.Group))
                {
                    skipped.Add(new SkippedDefault(row.Group, $"{row.From} → {row.To}", "Gruba kategori seçilmedi."));
                }

                continue;
            }

            if (row.Kind == DefaultRelationKind.Rule)
            {
                if (!rules.Any(r => r.CategoryId == categoryId && r.FromPattern == row.From))
                {
                    db.CodeRules.Add(new BaseCodeRule
                    {
                        Id = Guid.CreateVersion7(), CompanyId = companyId, CategoryId = categoryId, FromPattern = row.From, ToPattern = row.To, Note = row.Note,
                    });
                    rules.Add(new { CategoryId = categoryId, FromPattern = row.From });
                    ruleCount++;
                }

                continue;
            }

            var (from, to) = (CodeNormalizer.Normalize(row.From), CodeNormalizer.Normalize(row.To));
            if (!aliases.Any(a => a.CategoryId == categoryId && (a.FromCode == from || (a.FromCode == to && a.ToCode == from))))
            {
                if (EquivalenceTableRules.Chained(from, to, aliases.Where(a => a.CategoryId == categoryId).Select(a => (a.FromCode, a.ToCode))) is { } chained)
                {
                    skipped.Add(new SkippedDefault(
                        row.Group, $"{row.From} → {row.To}", $"Eşler zincirlenemez: bu kategoride zaten {chained.From} → {chained.To} var."));
                    continue;
                }

                db.BaseCodeAliases.Add(new BaseCodeAlias
                {
                    Id = Guid.CreateVersion7(),
                    CompanyId = companyId,
                    CategoryId = categoryId,
                    FromCode = from,
                    ToCode = to,
                    Kind = row.Kind == DefaultRelationKind.Alias ? BaseCodeAliasKind.Full : BaseCodeAliasKind.Conditional,
                    Note = row.Note,
                });
                aliases.Add(new { CategoryId = categoryId, FromCode = from, ToCode = to });
                aliasCount++;
            }
        }

        return (relationCount, ruleCount, aliasCount);
    }
}
