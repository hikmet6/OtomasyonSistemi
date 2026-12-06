namespace Otomasyon.Modules.Inventory;

/// <summary>One pasted code: the line it first appears on (from 1), as typed (trimmed), and how often the paste holds it.</summary>
internal sealed record BinPasteEntry(int Line, string Text, int Occurrences);

/// <summary>A paste: the distinct codes in order, and <see cref="Count"/>, how many codes were pasted in all.</summary>
internal sealed record BinPaste(IReadOnlyList<BinPasteEntry> Entries, int Count);

/// <summary>
/// Reads codes pasted from a spreadsheet or typed by hand: one or more per line, separated by commas, semicolons or
/// tabs. Pieces are trimmed and blanks skipped; a code written twice (in any case) counts once, at its first line.
/// </summary>
internal static class BinPasteParser
{
    /// <summary>The most codes one paste may hold.</summary>
    public const int MaxCodes = 1000;

    private static readonly char[] Separators = [',', ';', '\t'];

    public static BinPaste Parse(IReadOnlyList<string?> lines)
    {
        var entries = new List<BinPasteEntry>();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        var count = 0;
        var lineNumber = 0;
        foreach (var block in lines)
        {
            // An entry may itself hold several lines (a whole text area sent as one).
            foreach (var line in (block ?? string.Empty).Split('\n'))
            {
                lineNumber++;
                foreach (var piece in line.Split(Separators, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    count++;
                    var key = piece.ToUpperInvariant();
                    if (index.TryGetValue(key, out var at))
                    {
                        entries[at] = entries[at] with { Occurrences = entries[at].Occurrences + 1 };
                    }
                    else
                    {
                        index[key] = entries.Count;
                        entries.Add(new BinPasteEntry(lineNumber, piece, 1));
                    }
                }
            }
        }

        return new BinPaste(entries, count);
    }
}
