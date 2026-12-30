namespace Otomasyon.Modules.Catalog.Contracts;

/// <summary>What brings the cards of a bucket together: a group kept by hand, an equivalence key, or nothing (the card alone).</summary>
public enum EquivalenceBucketKind
{
    Group = 1,
    Key = 2,
    Card = 3,
}

/// <summary>
/// The one bucket a card is counted in when equivalent cards are summed (T2-11; the demand of T2-12 uses it too). A manual
/// group goes before the key, and there is no transitive closure: a card with both leaves the cards of its key for its
/// group, so nothing is counted twice. The same key under another root category is another bucket; conditional equivalents
/// differ in their key and stay apart; card exceptions are not looked at.
/// </summary>
public readonly record struct EquivalenceBucket(EquivalenceBucketKind Kind, string Id)
{
    /// <summary>Between the canonical base code and the classes of an equivalence key: <c>6204|C3+KAPAK-2</c>.</summary>
    public const char KeyBaseSeparator = '|';

    public static EquivalenceBucket Of(Guid productId, Guid? groupId, ParseStatus parseStatus, string? equivalenceKey, Guid? rootCategoryId)
    {
        if (groupId is { } group)
        {
            return new(EquivalenceBucketKind.Group, $"G:{group}");
        }

        return parseStatus == ParseStatus.Parsed && !string.IsNullOrEmpty(equivalenceKey) && rootCategoryId is { } root
            ? new(EquivalenceBucketKind.Key, $"K:{root}:{equivalenceKey}")
            : new(EquivalenceBucketKind.Card, $"P:{productId}");
    }

    /// <summary>A key as people read it: "6004 · MUHUR-2", or the base code alone when it has no class.</summary>
    public static string KeyLabel(string equivalenceKey)
    {
        var at = equivalenceKey.IndexOf(KeyBaseSeparator, StringComparison.Ordinal);
        if (at < 0)
        {
            return equivalenceKey;
        }

        var classes = equivalenceKey[(at + 1)..];
        return classes.Length == 0 ? equivalenceKey[..at] : $"{equivalenceKey[..at]} · {classes}";
    }
}
