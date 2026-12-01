using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Parties.Persistence;

namespace Otomasyon.Modules.Parties;

internal sealed class PartyDirectory(PartiesDbContext db) : IPartyDirectory
{
    public async Task<PartySummary?> FindAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var party = await db.Parties.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
        return party is null ? null : PartyEndpoints.ToSummary(party);
    }

    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.Parties.AnyAsync(p => p.Id == id, cancellationToken);
}
