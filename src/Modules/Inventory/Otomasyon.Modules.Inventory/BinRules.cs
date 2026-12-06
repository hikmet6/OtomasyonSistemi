using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory;

/// <summary>Field limits of a bin; the code rules themselves are <see cref="BinCodeRules"/>, shared with the screens.</summary>
internal static class BinRules
{
    public const int CodeLength = BinCodeRules.MaxLength;
    public const int SortKeyLength = 80;
    public const int NoteLength = 100;

    /// <summary>The most rows one location listing returns; the screen filters on the client.</summary>
    public const int MaxListed = 5000;

    /// <summary>A trimmed note, null when blank; false when it is too long.</summary>
    public static bool TryNote(string? text, out string? note)
    {
        note = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        return note is null || note.Length <= NoteLength;
    }

    public const string NoteMessage = "Not en fazla 100 karakter olabilir.";
}
