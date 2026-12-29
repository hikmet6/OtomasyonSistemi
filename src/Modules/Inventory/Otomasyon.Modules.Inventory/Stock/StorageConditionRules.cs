using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>A storage condition of the starting list.</summary>
internal sealed record StorageConditionSeed(string Name, int Priority, bool IsDefault, bool IsUnspecified);

/// <summary>The storage condition a line gets, or why the requested one cannot be used.</summary>
internal readonly record struct ConditionChoice(Guid? Id, string? Problem)
{
    public static ConditionChoice Of(Guid id) => new(id, null);

    public static ConditionChoice Refused(string problem) => new(null, problem);
}

/// <summary>
/// The storage condition rules (Muhafaza Durumu): the starting list, the fields of a condition, and which condition goods
/// get when they come in, move, change condition or come back from Hasarlı.
/// </summary>
internal static class StorageConditionRules
{
    public const int NameLength = 40;
    public const int MinPriority = 1;
    public const int MaxPriority = 99;

    public const string UntrackedMessage = "Bu ürünün kategorisinde muhafaza durumu takip edilmez; durum Belirtilmemiş olur.";
    public const string UnknownMessage = "Muhafaza durumu bulunamadı ya da pasif.";

    /// <summary>The plan's seven conditions (§5, owner ruling S2); a smaller priority is consumed first.</summary>
    public static readonly IReadOnlyList<StorageConditionSeed> Seed =
    [
        new("Açık", 1, false, false),
        new("Açık Poşetli", 2, false, false),
        new("Kendi Poşet (Açık)", 3, false, false),
        new("Poşetli", 4, false, false),
        new("Kendi Poşet", 5, false, false),
        new("Kutulu", 6, true, false),
        new("Belirtilmemiş", 6, false, true),
    ];

    /// <summary>The field and message of the first broken rule; null when the request is fine.</summary>
    public static (string Field, string Message)? Check(SaveStorageConditionRequest request)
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

        if (request.Priority is < MinPriority or > MaxPriority)
        {
            return ("priority", $"Öncelik {MinPriority} ile {MaxPriority} arasında olmalı.");
        }

        return null;
    }

    /// <summary>
    /// Goods that come in: in an untracked category always "Belirtilmemiş"; in a tracked one the chosen active condition
    /// or the default.
    /// </summary>
    public static ConditionChoice ForEntry(bool tracks, Guid? requested, IReadOnlyList<StorageConditionInfo> conditions)
    {
        if (!tracks)
        {
            var unspecified = conditions.Single(c => c.IsUnspecified);
            return requested is null || requested == unspecified.Id ? ConditionChoice.Of(unspecified.Id) : ConditionChoice.Refused(UntrackedMessage);
        }

        if (requested is null)
        {
            return conditions.SingleOrDefault(c => c.IsDefault && c.IsActive) is { } fallback
                ? ConditionChoice.Of(fallback.Id)
                : ConditionChoice.Refused("Varsayılan muhafaza durumu yok; bir durum seçin.");
        }

        return Active(requested.Value, conditions);
    }

    /// <summary>A move keeps the condition of the goods; naming another one is refused.</summary>
    public static ConditionChoice ForMove(Guid source, Guid? requested) =>
        requested is null || requested == source
            ? ConditionChoice.Of(source)
            : ConditionChoice.Refused("Bu işlem muhafaza durumunu değiştirmez; durum için Muhafaza Değiştir kullanılır.");

    /// <summary>A condition change needs another active condition, on a product whose category tracks it.</summary>
    public static ConditionChoice ForChange(bool tracks, Guid source, Guid? requested, IReadOnlyList<StorageConditionInfo> conditions)
    {
        if (!tracks)
        {
            return ConditionChoice.Refused("Bu ürünün kategorisinde muhafaza durumu takip edilmez.");
        }

        if (requested is null || requested == source)
        {
            return ConditionChoice.Refused("Yeni muhafaza durumunu seçin.");
        }

        return Active(requested.Value, conditions);
    }

    /// <summary>Goods back from Hasarlı, or from the areas of a document (T2-09, S21), keep their condition, or take a new one the category allows.</summary>
    public static ConditionChoice ForRestore(bool tracks, Guid source, Guid? requested, IReadOnlyList<StorageConditionInfo> conditions)
    {
        if (requested is null || requested == source)
        {
            return ConditionChoice.Of(source);
        }

        return tracks ? Active(requested.Value, conditions) : ConditionChoice.Refused(UntrackedMessage);
    }

    private static ConditionChoice Active(Guid id, IReadOnlyList<StorageConditionInfo> conditions) =>
        conditions.Any(c => c.Id == id && c.IsActive) ? ConditionChoice.Of(id) : ConditionChoice.Refused(UnknownMessage);
}
