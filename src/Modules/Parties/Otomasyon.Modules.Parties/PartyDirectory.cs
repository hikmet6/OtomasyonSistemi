using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Parties.Persistence;

namespace Otomasyon.Modules.Parties;

internal sealed class PartyDirectory(PartiesDbContext db) : IPartyDirectory
{
    public Task<PartyReference?> FindAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.Parties.AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new PartyReference(p.Id, p.Code, p.Title, p.IsSupplier, p.IsActive))
            .SingleOrDefaultAsync(cancellationToken);
}
