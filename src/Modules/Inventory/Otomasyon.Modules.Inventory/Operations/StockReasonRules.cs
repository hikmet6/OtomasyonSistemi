using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>A reason of the starting list.</summary>
internal sealed record StockReasonSeed(StockReasonScope Scope, string Name, bool RequiresNote, int SortOrder);

/// <summary>
/// The reason (Gerekçe) rules (issue 11): a name unique per scope regardless of case and Turkish letters, the text the
/// movement records (the name, and the note after a colon), and the starting list.
/// </summary>
internal static class StockReasonRules
{
    public const int NameLength = 80;

    /// <summary>The ledger's reason column.</summary>
    public const int TextLength = MovementRules.ReasonLength;

    public const int MaxSortOrder = 9999;

    public const string NoteRequiredMessage = "Bu gerekçe için açıklama yazın.";

    public static readonly IReadOnlyList<StockReasonSeed> Seed = Build(
        (StockReasonScope.Waste, ["Kırık / hasarlı", "Paslanma / bozulma", "Kayıp", "Numune / deneme"]),
        (StockReasonScope.Correction, ["Yanlış rafa konmuş", "Raf / etiket karışıklığı"]),
        (StockReasonScope.Damage, ["Taşımada hasar", "Depoda hasar", "Müşteriden hasarlı döndü"]),
        (StockReasonScope.Adjustment, ["Rafta bulundu, sistemde yoktu", "Açılış stoğunda eksik kalmıştı"]),
        (StockReasonScope.CountDifference, ["Sayım farkı", "Açılış stoğundaki hata"]),
        (StockReasonScope.Reversal, ["Yanlış girildi", "Mükerrer kayıt"]));

    /// <summary>The key names are unique by (fold of the name, scope).</summary>
    public static string Key(string name) => SearchText.Fold(name.Trim(), NameLength);

    /// <summary>The field and message of the first broken rule; null when the request is fine.</summary>
    public static (string Field, string Message)? Check(SaveStockReasonRequest request)
    {
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > NameLength)
        {
            return ("name", $"Ad gerekli ve en fazla {NameLength} karakter olabilir.");
        }

        if (SearchText.Fold(name).Length == 0)
        {
            return ("name", "Ad yalnızca işaretlerden oluşamaz.");
        }

        if (!Enum.IsDefined(request.Scope))
        {
            return ("scope", "Kapsam geçersiz.");
        }

        if (request.SortOrder is < 0 or > MaxSortOrder)
        {
            return ("sortOrder", $"Sıra 0 ile {MaxSortOrder} arasında olmalı.");
        }

        return null;
    }

    /// <summary>What the movement records: the reason's name, and the note after a colon when one is written.</summary>
    public static string Text(string name, string? note) =>
        string.IsNullOrWhiteSpace(note) ? name.Trim() : $"{name.Trim()}: {note.Trim()}";

    /// <summary>A reason that requires a note gets one, and the recorded text fits the ledger (it is refused, never cut).</summary>
    public static (string Field, string Message)? CheckNote(bool requiresNote, string name, string? note)
    {
        if (requiresNote && string.IsNullOrWhiteSpace(note))
        {
            return ("note", NoteRequiredMessage);
        }

        return Text(name, note).Length > TextLength
            ? ("note", $"Gerekçe ve açıklama birlikte en çok {TextLength} karakter olabilir.")
            : null;
    }

    private static List<StockReasonSeed> Build(params (StockReasonScope Scope, string[] Names)[] scopes) =>
        [.. scopes.SelectMany(s => s.Names
            .Select((name, i) => new StockReasonSeed(s.Scope, name, false, (i + 1) * 10))
            .Append(new StockReasonSeed(s.Scope, "Diğer", true, 900)))];
}
