using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Catalog.Writing;

/// <summary>
/// Writes categories with their attribute template: the one place the category rules live (prefix and code-scheme
/// locks, the parent loop check). A new category is opened together with its internal-code counter row.
/// </summary>
internal sealed class CategoryWriter(CatalogDbContext db, ICompanyDirectory company, EquivalenceVersions versions)
{
    private static readonly ApiProblems.UniqueIndex DuplicatePrefix =
        new("IX_Categories_CompanyId_CodePrefix", "codePrefix", "Bu önekle bir kategori zaten var.");

    private const string StaleMessage = "Kategori siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";

    public async Task<WriteResult<Category>> CreateAsync(SaveCategoryRequest request, CancellationToken cancellationToken)
    {
        var category = new Category { Id = Guid.CreateVersion7() };
        if (await ApplyAsync(request, category, cancellationToken) is { } problem)
        {
            return problem;
        }

        category.CompanyId = await company.GetCompanyIdAsync(cancellationToken);
        db.Categories.Add(category);
        db.CategoryCounters.Add(new CategoryCounter { CategoryId = category.Id });
        return await WriterSaves.SaveUniqueAsync(db, cancellationToken, DuplicatePrefix) is { } saveProblem ? saveProblem : category;
    }

    public async Task<WriteResult<Category>> UpdateAsync(Guid id, SaveCategoryRequest request, CancellationToken cancellationToken)
    {
        var category = await db.Categories.Include(c => c.Attributes).SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (category is null)
        {
            return WriteError.NotFound;
        }

        if (RowVersions.IsStale(request.RowVersion, category.RowVersion))
        {
            return WriteError.Conflict(StaleMessage);
        }

        var (parent, mode) = (category.ParentId, category.EquivalenceMode);
        if (await ApplyAsync(request, category, cancellationToken) is { } problem)
        {
            return problem;
        }

        // The template's rows are the category's too: a change of theirs alone moves its version.
        db.Entry(category).State = EntityState.Modified;
        try
        {
            // The parent decides the root (the key space) and the dictionary chain; the mode decides whether codes are read at all.
            if (category.ParentId != parent || category.EquivalenceMode != mode)
            {
                return await versions.SaveAndRaiseAsync(() => WriterSaves.SaveUniqueAsync(db, cancellationToken, DuplicatePrefix), [new(category.Id, null)], cancellationToken)
                    is { } raiseProblem ? raiseProblem : category;
            }

            return await WriterSaves.SaveUniqueAsync(db, cancellationToken, DuplicatePrefix) is { } saveProblem ? saveProblem : category;
        }
        catch (DbUpdateConcurrencyException)
        {
            return WriteError.Conflict(StaleMessage);
        }
    }

    /// <summary>Checks the request and, when it is fine, copies it onto the category (and its template); otherwise returns the error.</summary>
    private async Task<WriteError?> ApplyAsync(SaveCategoryRequest request, Category category, CancellationToken cancellationToken)
    {
        var isNew = db.Entry(category).State == EntityState.Detached;

        var name = DefinitionRules.Text(request.Name, DefinitionRules.NameLength);
        if (name is null)
        {
            return WriteError.Invalid("name", $"Ad gerekli ve en fazla {DefinitionRules.NameLength} karakter olabilir.");
        }

        if (DefinitionRules.IsOnlyMarks(name))
        {
            return WriteError.Invalid("name", DefinitionRules.OnlyMarksMessage);
        }

        // The invariant culture keeps an i an I; Turkish casing would turn it into İ.
        var prefix = (request.CodePrefix ?? string.Empty).Trim().ToUpperInvariant();
        if (prefix.Length is < CategoryRules.PrefixMinLength or > CategoryRules.PrefixMaxLength || !CategoryRules.PrefixFormat().IsMatch(prefix))
        {
            return WriteError.Invalid(
                "codePrefix",
                $"Kod öneki {CategoryRules.PrefixMinLength}-{CategoryRules.PrefixMaxLength} karakter olmalı; harfle başlamalı ve yalnızca harf (A-Z) ve rakam içermeli.");
        }

        if (!isNew && prefix != category.CodePrefix && await db.Products.AnyAsync(p => p.CategoryId == category.Id, cancellationToken))
        {
            return WriteError.Invalid("codePrefix", "Kategoride stok kartı varken kod öneki değiştirilemez.");
        }

        if (request.TargetMonths is < CategoryTargetMonths.Min or > CategoryTargetMonths.Max)
        {
            return WriteError.Invalid("targetMonths", CategoryTargetMonths.RangeMessage);
        }

        if (!Enum.IsDefined(request.EquivalenceMode))
        {
            return WriteError.Invalid("equivalenceMode", "Eşdeğerlik modu Otomatik ya da Elle olmalı.");
        }

        if (!Enum.IsDefined(request.CodeScheme))
        {
            return WriteError.Invalid("codeScheme", "Kod şeması Standart ya da Kayış olmalı.");
        }

        // A base code's canonical code (and its belt dimensions) were read by the old scheme.
        if (!isNew && request.CodeScheme != category.CodeScheme && await db.BaseCodes.AnyAsync(b => b.CategoryId == category.Id, cancellationToken))
        {
            return WriteError.Invalid("codeScheme", "Ana kodu olan kategorinin kod şeması değiştirilemez.");
        }

        if (request.ParentId is { } parentId && await ParentProblemAsync(category.Id, parentId, cancellationToken) is { } parentProblem)
        {
            return WriteError.Invalid("parentId", parentProblem);
        }

        var attributes = request.Attributes ?? [];
        if (attributes.Count > CategoryRules.MaxAttributes)
        {
            return WriteError.Invalid("attributes", $"Bir kategoride en çok {CategoryRules.MaxAttributes} özellik olabilir.");
        }

        var rows = new List<(SaveAttributeRequest Request, string Name, string? Unit)>();
        foreach (var attribute in attributes)
        {
            var attributeName = DefinitionRules.Text(attribute.Name, DefinitionRules.NameLength);
            if (attributeName is null)
            {
                return WriteError.Invalid("attributes", $"Özellik adı gerekli ve en fazla {DefinitionRules.NameLength} karakter olabilir.");
            }

            if (rows.Any(r => string.Equals(r.Name, attributeName, StringComparison.OrdinalIgnoreCase)))
            {
                return WriteError.Invalid("attributes", $"\"{attributeName}\" özelliği birden çok kez yazılmış.");
            }

            var unit = string.IsNullOrWhiteSpace(attribute.Unit) ? null : attribute.Unit.Trim();
            if (unit?.Length > DefinitionRules.SymbolLength)
            {
                return WriteError.Invalid("attributes", $"Özellik birimi en fazla {DefinitionRules.SymbolLength} karakter olabilir.");
            }

            if (!Enum.IsDefined(attribute.ValueType))
            {
                return WriteError.Invalid("attributes", "Özellik tipi Sayı ya da Metin olmalı.");
            }

            if (attribute.Id is { } attributeId && category.Attributes.All(a => a.Id != attributeId))
            {
                return WriteError.Invalid("attributes", "Özellik bu kategoriye ait değil.");
            }

            if (SizeRoleProblem(attribute, attributeName, rows.Select(r => r.Request)) is { } roleProblem)
            {
                return WriteError.Invalid("attributes", roleProblem);
            }

            rows.Add((attribute, attributeName, unit));
        }

        var keptIds = rows.Where(r => r.Request.Id is not null).Select(r => r.Request.Id!.Value).ToHashSet();
        var removed = category.Attributes.Where(a => !keptIds.Contains(a.Id)).ToList();
        if (removed.Count > 0)
        {
            var removedIds = removed.Select(a => a.Id).ToList();
            if (await db.BaseCodeValues.AnyAsync(v => removedIds.Contains(v.AttributeId), cancellationToken))
            {
                return WriteError.Invalid("attributes", "Ana kod değeri olan bir özellik şablondan çıkarılamaz.");
            }
        }

        category.Name = name;
        category.CodePrefix = prefix;
        category.ParentId = request.ParentId;
        category.TracksStorageCondition = request.TracksStorageCondition;
        category.AllowsLotNumber = request.AllowsLotNumber;
        category.TargetMonths = request.TargetMonths;
        category.EquivalenceMode = request.EquivalenceMode;
        category.CodeScheme = request.CodeScheme;

        foreach (var attribute in removed)
        {
            category.Attributes.Remove(attribute);
            db.AttributeDefinitions.Remove(attribute);
        }

        for (var order = 0; order < rows.Count; order++)
        {
            var (row, attributeName, unit) = rows[order];
            var attribute = row.Id is { } id ? category.Attributes.Single(a => a.Id == id) : null;
            if (attribute is null)
            {
                attribute = new AttributeDefinition { Id = Guid.CreateVersion7(), CategoryId = category.Id };
                category.Attributes.Add(attribute);
            }

            // A template with values already entered keeps what kind of value each attribute holds.
            if (attribute.ValueType != row.ValueType && row.Id is not null
                && await db.BaseCodeValues.AnyAsync(v => v.AttributeId == attribute.Id, cancellationToken))
            {
                return WriteError.Invalid("attributes", $"\"{attributeName}\" özelliğinin değeri girilmiş; tipi değiştirilemez.");
            }

            attribute.Name = attributeName;
            attribute.Unit = unit;
            attribute.ValueType = row.ValueType;
            attribute.IncludedInBaseCode = row.IncludedInBaseCode;
            attribute.IsSearchable = row.IsSearchable;
            attribute.SortOrder = order;
            attribute.SizeRole = row.SizeRole;
        }

        return null;
    }

    /// <summary>
    /// Why an attribute cannot have its size role (issue 08): only a number holds a size, and each role belongs to one
    /// attribute of the category at most. Null when it can.
    /// </summary>
    private static string? SizeRoleProblem(SaveAttributeRequest attribute, string name, IEnumerable<SaveAttributeRequest> earlier)
    {
        if (!Enum.IsDefined(attribute.SizeRole))
        {
            return "Ölçü rolü Yok, İç çap (d), Dış çap (D) ya da Genişlik (B) olmalı.";
        }

        if (attribute.SizeRole == AttributeSizeRole.None)
        {
            return null;
        }

        if (attribute.ValueType != AttributeValueType.Number)
        {
            return $"\"{name}\" özelliği sayı tipinde değil; ölçü rolü yalnız sayı tipindeki özelliğe verilebilir.";
        }

        return earlier.Any(a => a.SizeRole == attribute.SizeRole)
            ? $"\"{SizeRoleName(attribute.SizeRole)}\" ölçü rolü birden çok özelliğe verilmiş; bir kategoride her rol en çok bir özellikte olabilir."
            : null;
    }

    private static string SizeRoleName(AttributeSizeRole role) => role switch
    {
        AttributeSizeRole.Bore => "İç çap (d)",
        AttributeSizeRole.Outer => "Dış çap (D)",
        AttributeSizeRole.Width => "Genişlik (B)",
        _ => "Yok",
    };

    /// <summary>Why the category cannot sit under that parent, or null when it can.</summary>
    private async Task<string?> ParentProblemAsync(Guid categoryId, Guid parentId, CancellationToken cancellationToken)
    {
        var parents = await db.Categories.AsNoTracking().Select(c => new { c.Id, c.ParentId }).ToDictionaryAsync(c => c.Id, c => c.ParentId, cancellationToken);
        if (!parents.ContainsKey(parentId))
        {
            return "Üst kategori bulunamadı.";
        }

        // Walk up from the new parent: meeting the category itself would close a loop.
        for (Guid? current = parentId; current is { } id; current = parents.GetValueOrDefault(id))
        {
            if (id == categoryId)
            {
                return "Bir kategori kendisinin ya da alt kategorilerinin altına taşınamaz.";
            }
        }

        return null;
    }
}
