using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Persistence;

namespace Otomasyon.Modules.Catalog.Writing;

/// <summary>
/// Which barcodes the database takes for one although they are spelled differently: its collation reads full-width digits as the
/// plain ones and passes over some invisible characters that come along with copied text. The unique index compares that way, so
/// the card rules must too. Only the database is asked, never guessed at, and only when a barcode has a character outside plain
/// ASCII: two plain ones are equal when they differ in case only, which the callers compare themselves.
/// </summary>
internal sealed class BarcodeSpellings
{
    public static readonly BarcodeSpellings None = new();

    private readonly Dictionary<string, List<string>> others = new(StringComparer.OrdinalIgnoreCase);

    private BarcodeSpellings()
    {
    }

    /// <summary>Compares these barcodes with each other: one query, and none when all are plain.</summary>
    public static async Task<BarcodeSpellings> LoadAsync(CatalogDbContext db, IReadOnlyCollection<string> barcodes, CancellationToken cancellationToken)
    {
        var unusual = barcodes.Where(b => b.Any(c => c is < ' ' or > '~')).ToList();
        if (unusual.Count == 0)
        {
            return None;
        }

        // The columns of OPENJSON have the collation of the database, as the barcode column has. The hint: SQL Server takes both
        // lists for short ones and would compare every barcode with every other.
        var pairs = await db.Database.SqlQuery<Pair>(
            $"""
            SELECT u.[Text] AS [First], b.[Text] AS [Second]
            FROM OPENJSON({JsonSerializer.Serialize(unusual)}) WITH ([Text] nvarchar(50) '$') AS u
            INNER HASH JOIN OPENJSON({JsonSerializer.Serialize(barcodes)}) WITH ([Text] nvarchar(50) '$') AS b ON u.[Text] = b.[Text]
            """).ToListAsync(cancellationToken);
        var spellings = new BarcodeSpellings();
        foreach (var (first, second) in pairs.Where(p => !string.Equals(p.First, p.Second, StringComparison.OrdinalIgnoreCase)))
        {
            spellings.Add(first, second);
            spellings.Add(second, first);
        }

        return spellings;
    }

    /// <summary>The barcode and every other spelling of it.</summary>
    public IEnumerable<string> Of(string barcode) => others.TryGetValue(barcode, out var same) ? same.Prepend(barcode) : [barcode];

    /// <summary>The first of a card's barcodes that is one before it in another spelling, null when all are different.</summary>
    public string? RepeatedIn(IReadOnlyList<string> barcodes) =>
        others.Count == 0 ? null : barcodes.Where((b, i) => barcodes.Take(i).Intersect(Of(b), StringComparer.OrdinalIgnoreCase).Any()).FirstOrDefault();

    private void Add(string barcode, string other)
    {
        if (!others.TryGetValue(barcode, out var same))
        {
            others[barcode] = same = [];
        }

        same.Add(other);
    }

    private sealed record Pair(string First, string Second);
}
