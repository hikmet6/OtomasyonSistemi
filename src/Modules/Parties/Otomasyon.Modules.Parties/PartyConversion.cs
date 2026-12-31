using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Parties.Persistence;

namespace Otomasyon.Modules.Parties;

/// <summary>
/// Makes a candidate a customer. An edit written at the same moment is not lost: the card is read again and the flag set on what it is
/// then, as often as it takes. A try fails only when another save went through, so the tries end with the edits.
/// </summary>
internal sealed class PartyConversion(PartiesDbContext db) : IPartyConversion
{
    public async Task<PartyConversionResult> MakeCustomerAsync(Guid id, CancellationToken cancellationToken = default)
    {
        while (true)
        {
            var party = await db.Parties.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
            if (party is null)
            {
                return new(PartyConversionOutcome.NotFound);
            }

            if (party.IsCandidate)
            {
                db.Attach(party);
                try
                {
                    party.IsCustomer = true;
                    party.IsCandidate = false;
                    await db.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateConcurrencyException)
                {
                    continue;
                }
                finally
                {
                    db.Entry(party).State = EntityState.Detached;
                }
            }

            return new(
                party.IsCustomer ? PartyConversionOutcome.Customer : PartyConversionOutcome.NotCandidate,
                new PartyReference(party.Id, party.Code, party.Title, party.IsSupplier, party.IsActive, party.IsCustomer, party.IsCandidate));
        }
    }
}
