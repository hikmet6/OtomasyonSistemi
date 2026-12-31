using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Catalog.Writing;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Catalog.Belts;

/// <summary>Loads the standard profiles (<see cref="StandardBeltProfiles"/>) by hand, like the default dictionary (<see cref="EquivalenceDefaultsLoader"/>).</summary>
internal sealed class BeltProfileDefaultsLoader(CatalogDbContext db, ICompanyDirectory company, EquivalenceVersions versions, ICatalogChangeFeed feed)
{
    /// <summary>
    /// Adds the standard profiles that are missing (by canonical code), with standard widths and heights and no
    /// Li/Lw/La offsets (the owner enters those), and the standard equivalent pairs whose two profiles exist.
    /// </summary>
    public async Task<WriteResult<LoadDefaultBeltProfilesResult>> LoadAsync(CancellationToken cancellationToken)
    {
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var existing = await db.BeltProfiles.ToDictionaryAsync(p => p.CanonicalCode, StringComparer.Ordinal, cancellationToken);
        var added = new List<string>();
        foreach (var standard in StandardBeltProfiles.All.Where(s => !existing.ContainsKey(s.Code)))
        {
            var profile = new BeltProfile
            {
                Id = Guid.CreateVersion7(),
                CompanyId = companyId,
                Code = standard.Code,
                CanonicalCode = standard.Code,
                Kind = standard.Kind,
                Structure = standard.Structure,
                TopWidthMm = standard.TopWidthMm,
                HeightMm = standard.HeightMm,
                DefaultLengthType = standard.DefaultLengthType,
            };
            db.BeltProfiles.Add(profile);
            existing.Add(profile.CanonicalCode, profile);
            added.Add(profile.CanonicalCode);
        }

        var pairs = await db.BeltProfileEquivalences.ToListAsync(cancellationToken);
        var paired = false;
        foreach (var (first, second) in StandardBeltProfiles.Pairs)
        {
            if (existing.TryGetValue(first, out var a) && existing.TryGetValue(second, out var b))
            {
                var (low, high) = SqlGuidOrder.Ordered(a.Id, b.Id);
                if (!pairs.Any(p => p.ProfileAId == low && p.ProfileBId == high))
                {
                    db.BeltProfileEquivalences.Add(new BeltProfileEquivalence { ProfileAId = low, ProfileBId = high });
                    paired = true;
                }
            }
        }

        var result = new LoadDefaultBeltProfilesResult(added);
        var save = () => WriterSaves.SaveUniqueAsync(db, cancellationToken, BeltProfileRules.DuplicateCode);
        if (added.Count > 0)
        {
            return await versions.SaveAndRaiseAsync(save, await versions.BeltScopeAsync(cancellationToken), cancellationToken) is { } refused ? refused : result;
        }

        if (await save() is { } problem)
        {
            return problem;
        }

        // Only pairs added: no profile changed, but the index reads the pairs with the definitions.
        if (paired)
        {
            await feed.DefinitionsChangedAsync();
        }

        return result;
    }
}
