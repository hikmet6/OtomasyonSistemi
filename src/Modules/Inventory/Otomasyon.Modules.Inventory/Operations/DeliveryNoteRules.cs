using System.Globalization;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>The delivery slip (Teslim fişi, T2-04 K13, K15) without a database: its number and "Teslim alan".</summary>
internal static class DeliveryNoteRules
{
    public const int CodeLength = 20;

    public const int ReceivedByLength = 100;

    public const string NotASaleMessage = "Teslim alan yalnız satışta yazılır.";

    public static string CodeFor(long number) => string.Create(CultureInfo.InvariantCulture, $"TF-{number:D6}");

    /// <summary>The name as it is stored: trimmed, null when nothing was written.</summary>
    public static string? ReceivedBy(string? name) => string.IsNullOrWhiteSpace(name) ? null : name.Trim();

    /// <summary>Null when the name is empty or fits.</summary>
    public static string? CheckReceivedBy(string? name) =>
        ReceivedBy(name)?.Length > ReceivedByLength ? $"Teslim alan en çok {ReceivedByLength} karakter olabilir." : null;
}
