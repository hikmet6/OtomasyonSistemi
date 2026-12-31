using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Catalog.Writing;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Excel;

/// <summary>
/// Finds the cards a file names, by İç kod or by Marka and Tam kod; loaded once per part. The files have no category, so a
/// full code no card is written with is read as a belt code and looked for in the belt categories (<see cref="CardLookup"/>).
/// </summary>
internal sealed class ExcelCards(CatalogDbContext db, ProductWriter writer, CardLookup lookup)
{
    private Dictionary<string, Guid> byInternalCode = new(StringComparer.Ordinal);
    private IReadOnlyDictionary<(Guid BrandId, string Normalized), Guid> byKey = new Dictionary<(Guid, string), Guid>();
    private IReadOnlyDictionary<(Guid BrandId, string BeltCode), Guid> byBelt = new Dictionary<(Guid, string), Guid>();

    /// <param name="writing">Whether the part is about to be written: belt cards opened or renamed since the check are then read again.</param>
    public async Task LoadAsync(
        IEnumerable<(string InternalCode, string Brand, string Designation)> references, bool writing, CancellationToken cancellationToken)
    {
        await lookup.LoadAsync(cancellationToken);
        var names = lookup.Names;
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
            .Select(r => (BrandId: names.Brand(r.Brand).Brand!.Id, Normalized: CodeNormalizer.Normalize(r.Designation), r.Designation)).ToList();
        byKey = await writer.FindByKeysAsync(keys.Select(k => (k.BrandId, k.Normalized)), cancellationToken);
        byBelt = await lookup.BeltCardsAsync(
            [.. keys.Where(k => !byKey.ContainsKey((k.BrandId, k.Normalized)) && lookup.BeltCode(k.Designation) is not null).Select(k => k.BrandId).Distinct()],
            writing, cancellationToken);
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

        var (brand, problem) = lookup.Names.Brand(row[brandColumn]);
        if (brand is null)
        {
            issues.Add(new(brandColumn, problem ?? CatalogNames.NotFound("Marka", row[brandColumn], "Tanımlar › Markalar'a")));
            return null;
        }

        if (byKey.TryGetValue((brand.Id, CodeNormalizer.Normalize(row[designationColumn])), out var found)
            || (lookup.BeltCode(row[designationColumn]) is { } belt && byBelt.TryGetValue((brand.Id, belt), out found)))
        {
            return found;
        }

        issues.Add(new(designationColumn, $"Kart bulunamadı: {row[brandColumn]} {row[designationColumn]}{notFoundNote}."));
        return null;
    }
}
