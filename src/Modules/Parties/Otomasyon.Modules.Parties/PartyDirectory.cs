using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Parties.Persistence;

namespace Otomasyon.Modules.Parties;

internal sealed class PartyDirectory(PartiesDbContext db, ICompanyDirectory company) : IPartyDirectory
{
    private const int Chunk = 1000;

    public Task<PartyReference?> FindAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.Parties.AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new PartyReference(p.Id, p.Code, p.Title, p.IsSupplier, p.IsActive, p.IsCustomer, p.IsCandidate))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<PartyReference?> FindRetailAsync(CancellationToken cancellationToken = default) =>
        await FindAsync(RetailParty.IdFor(await company.GetCompanyIdAsync(cancellationToken)), cancellationToken);

    public Task<string?> FindAddressAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.Parties.AsNoTracking().Where(p => p.Id == id).Select(p => p.Address).SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, PartyReference>> FindManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default)
    {
        var found = new Dictionary<Guid, PartyReference>();
        foreach (var chunk in ids.Distinct().Chunk(Chunk))
        {
            var rows = await db.Parties.AsNoTracking()
                .Where(p => chunk.Contains(p.Id))
                .Select(p => new PartyReference(p.Id, p.Code, p.Title, p.IsSupplier, p.IsActive, p.IsCustomer, p.IsCandidate))
                .ToListAsync(cancellationToken);
            foreach (var row in rows)
            {
                found[row.Id] = row;
            }
        }

        return found;
    }

    public async Task<IReadOnlyDictionary<string, PartyReference>> FindByCodesAsync(IReadOnlyCollection<string> codes, CancellationToken cancellationToken = default)
    {
        var found = new Dictionary<string, PartyReference>(StringComparer.Ordinal);
        foreach (var chunk in codes.Select(c => c.Trim().ToUpperInvariant()).Distinct().Chunk(Chunk))
        {
            var rows = await db.Parties.AsNoTracking()
                .Where(p => chunk.Contains(p.Code))
                .Select(p => new PartyReference(p.Id, p.Code, p.Title, p.IsSupplier, p.IsActive, p.IsCustomer, p.IsCandidate))
                .ToListAsync(cancellationToken);
            foreach (var row in rows)
            {
                found[row.Code.ToUpperInvariant()] = row;
            }
        }

        return found;
    }
}
