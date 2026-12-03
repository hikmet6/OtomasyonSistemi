using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Persistence;

namespace Otomasyon.Modules.Catalog.Belts;

/// <summary>The belt profile table as the parser takes it; passive profiles included, so searches still read them.</summary>
internal sealed class BeltProfileSource(CatalogDbContext db)
{
    public async Task<IReadOnlyList<BeltProfileInfo>> GetAsync(CancellationToken cancellationToken) =>
        await db.BeltProfiles.AsNoTracking()
            .Select(p => new BeltProfileInfo(
                p.Id, p.Code, p.CanonicalCode, p.Kind, p.Structure, p.TopWidthMm, p.DefaultLengthType, p.EffectiveOffsetMm, p.OuterOffsetMm, p.IsActive))
            .ToListAsync(cancellationToken);

    public static BeltProfileInfo Info(BeltProfile p) =>
        new(p.Id, p.Code, p.CanonicalCode, p.Kind, p.Structure, p.TopWidthMm, p.DefaultLengthType, p.EffectiveOffsetMm, p.OuterOffsetMm, p.IsActive);
}
