using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Persistence;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>
/// How cards join an equivalence group, for the screen (<see cref="EquivalenceExceptionEndpoints"/>) and the Excel template
/// (issue 13). The caller opens the transaction and holds its groups, in id order when there are several, before any card.
/// </summary>
internal static class EquivalenceGroupMembers
{
    public static readonly string LimitMessage = $"Bir grupta en çok {EquivalenceRules.ListCount} kart olabilir.";

    /// <summary>
    /// Holds a group to the end of the transaction, before any of its cards (the Excel import too, so nobody waits crosswise): of two changes of the members the second sees what
    /// the first left, and a deletion waits for them. False when there is no such group.
    /// </summary>
    public static async Task<bool> HoldAsync(CatalogDbContext db, Guid id, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<Guid>($"SELECT [Id] AS [Value] FROM [catalog].[EquivalenceGroups] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {id}")
            .ToListAsync(cancellationToken)).Count > 0;

    /// <summary>
    /// Puts the cards (each named once) in the group; one already in it counts as joined. False when another group took a
    /// card meanwhile: it is not taken from there, and the caller must not commit.
    /// </summary>
    public static async Task<bool> JoinAsync(CatalogDbContext db, Guid id, IReadOnlyCollection<Guid> cardIds, CancellationToken cancellationToken)
    {
        var joined = 0;
        foreach (var chunk in cardIds.Chunk(1000))
        {
            joined += await db.Products.Where(p => chunk.Contains(p.Id) && (p.EquivalenceGroupId == null || p.EquivalenceGroupId == id))
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.EquivalenceGroupId, id), cancellationToken);
        }

        return joined == cardIds.Count;
    }
}
