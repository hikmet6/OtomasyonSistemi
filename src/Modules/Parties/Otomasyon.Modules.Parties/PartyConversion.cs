using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Parties.Persistence;

namespace Otomasyon.Modules.Parties;

/// <summary>Makes a candidate a customer. An edit written at the same moment is not lost: the card is read again and the flag set on what it is then.</summary>
internal sealed class PartyConversion(PartiesDbContext db) : IPartyConversion
{
    private const int Attempts = 5;

    public async Task<PartyReference?> MakeCustomerAsync(Guid id, CancellationToken cancellationToken = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            var party = await db.Parties.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
            if (party is null)
            {
                return null;
            }

            if (!party.IsCustomer)
            {
                db.Attach(party);
                try
                {
                    party.IsCustomer = true;
                    party.IsCandidate = false;
                    await db.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateConcurrencyException) when (attempt < Attempts)
                {
                    continue;
                }
                finally
                {
                    db.Entry(party).State = EntityState.Detached;
                }
            }

            return new PartyReference(party.Id, party.Code, party.Title, party.IsSupplier, party.IsActive, party.IsCustomer, party.IsCandidate);
        }
    }
}
