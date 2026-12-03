using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;

namespace Otomasyon.Modules.Catalog.Belts;

/// <summary>
/// The belt side of the code search. A belt code (<c>SPC 5244 Li</c>) finds the base code it reads into, whatever
/// length type it was written in; a size query (<c>17x1350</c>) finds every belt base code whose profile has that top
/// width and whose reference length is that length (plain and cogged together); a size no classic or narrow profile
/// has is no size query, so its text is searched as text (<c>100x300</c> in a card name). Both go through the
/// (profile, reference length) index; nothing is matched with LIKE.
/// </summary>
internal sealed class BeltSearch(CatalogDbContext db, BeltProfileSource profiles)
{
    /// <summary>
    /// The ids of the base codes the text reads into, as a query to use inside another; null when the text is no
    /// belt code and no size query. A size query replaces the text search (it is no code text), a belt code adds to it.
    /// </summary>
    public sealed record Match(bool IsSizeQuery, IQueryable<Guid> BaseCodeIds);

    /// <summary>
    /// A size written as text in one spelling: blanks dropped and the separator (x, X, *, ×) made an X, so <c>100 * 300</c>
    /// reads <c>100X300</c>; null when the text is no size. The text search uses it when no classic or narrow profile has
    /// that width (<see cref="FindAsync"/> gives null): it compares it with the stored name or code after the database
    /// has dropped the blanks and replaced <c>*</c> and <c>×</c> with X, the same spelling rule on both sides.
    /// </summary>
    public static string? SizeText(string? text) =>
        BeltCodeParser.Parse(text, []) is BeltSizeQuery
            ? string.Concat(text!.Where(c => !char.IsWhiteSpace(c)).Select(c => c is 'x' or '*' or '×' ? 'X' : char.ToUpperInvariant(c)))
            : null;

    public async Task<Match?> FindAsync(string? text, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var table = await profiles.GetAsync(cancellationToken);
        switch (BeltCodeParser.Parse(text, table))
        {
            case ParsedBeltCode code:
                var profileId = code.Profile.Id;
                var length = code.ReferenceLengthMm;
                var ribs = code.RibCount;
                var width = code.WidthMm;
                return new Match(false, db.BeltSpecs
                    .Where(s => s.ProfileId == profileId && s.ReferenceLengthMm == length && s.RibCount == ribs && s.WidthMm == width)
                    .Select(s => s.BaseCodeId));

            case BeltSizeQuery size:
                var profileIds = table
                    .Where(p => p.Kind is BeltKind.Classic or BeltKind.Narrow && p.TopWidthMm == size.TopWidthMm)
                    .Select(p => p.Id)
                    .ToList();
                if (profileIds.Count == 0)
                {
                    return null;
                }

                var sizeLength = size.LengthMm;
                return new Match(true, db.BeltSpecs
                    .Where(s => profileIds.Contains(s.ProfileId) && s.ReferenceLengthMm == sizeLength)
                    .Select(s => s.BaseCodeId));

            default:
                return null;
        }
    }
}
