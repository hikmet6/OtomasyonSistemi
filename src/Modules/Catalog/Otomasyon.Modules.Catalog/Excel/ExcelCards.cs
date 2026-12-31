using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Catalog.Writing;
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
    /// <param name="notFoundNote">What the template adds, before the full stop, when no card has the brand and full code.</param>
    public Guid? Find(
        ExcelRow row, string internalCodeColumn, string brandColumn, string designationColumn, List<ExcelCellIssue> issues, string notFoundNote = "")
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

        issues.Add(new(designationColumn, $"Kart bulunamadı: {row[brandColumn]} {row[designationColumn]}{notFoundNote}."));
        return null;
    }
}
