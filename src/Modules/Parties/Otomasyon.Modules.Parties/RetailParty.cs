using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Parties.Persistence;

namespace Otomasyon.Modules.Parties;

/// <summary>
/// "Perakende" (T2-08, K11): the customer card for whoever gives no name at the counter. It is an ordinary card with a fixed id
/// made from the company, opened at startup while it is missing and never written again: what the owner makes of it stays. A
/// card of the owner's with the same name stands beside it, as titles are not unique.
/// </summary>
internal sealed class RetailParty(PartiesDbContext db, PartyWriter writer, ICompanyDirectory company)
{
    public const string Title = "Perakende";

    /// <summary>The first 16 bytes of SHA-256("party-retail:" + company).</summary>
    public static Guid IdFor(Guid companyId) => new(SHA256.HashData(Encoding.UTF8.GetBytes($"party-retail:{companyId:D}")).AsSpan(0, 16));

    public async Task EnsureAsync(CancellationToken cancellationToken)
    {
        var id = IdFor(await company.GetCompanyIdAsync(cancellationToken));
        if (await db.Parties.AnyAsync(p => p.Id == id, cancellationToken))
        {
            return;
        }

        var (_, problem) = await writer.CreateAsync(new SavePartyRequest(Title, PartyKind.Individual, IsCustomer: true), save: false, cancellationToken, id);
        if (problem is not null)
        {
            throw new InvalidOperationException($"The {Title} card was refused: {problem.Message}");
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Another server opened it at the same moment; its card stands.
            db.ChangeTracker.Clear();
            if (!await db.Parties.AnyAsync(p => p.Id == id, cancellationToken))
            {
                throw;
            }
        }
    }
}
