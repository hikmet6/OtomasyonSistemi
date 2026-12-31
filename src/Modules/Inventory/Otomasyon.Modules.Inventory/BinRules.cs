using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory;

/// <summary>Field limits of a bin; the code rules themselves are <see cref="BinCodeRules"/>, shared with the screens.</summary>
internal static class BinRules
{
    public const int CodeLength = BinCodeRules.MaxLength;
    public const int SortKeyLength = 80;
    public const int NoteLength = 100;

    public const int RowVersionLength = 8;

    /// <summary>A new version for a shelf that was opened or edited; random, as a product card's is.</summary>
    public static byte[] NewRowVersion() => System.Security.Cryptography.RandomNumberGenerator.GetBytes(RowVersionLength);

    /// <summary>The most rows one location listing returns; a screen that got them all filters by itself, one that did not asks again.</summary>
    public const int MaxListed = BinLists.Bins;

    /// <summary>A trimmed note, null when blank; false when it is too long.</summary>
    public static bool TryNote(string? text, out string? note)
    {
        note = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        return note is null || note.Length <= NoteLength;
    }

    public const string NoteMessage = "Not en fazla 100 karakter olabilir.";
}
