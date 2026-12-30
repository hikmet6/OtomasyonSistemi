using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>
/// The equivalence key (Eşdeğerlik Anahtarı): <c>canonical base code|class+class</c>, the classes of the determining
/// affixes without repeats and in ordinal order, so the key never depends on the culture or the order written.
/// </summary>
internal static class EquivalenceKeyBuilder
{
    public const char BaseSeparator = EquivalenceBucket.KeyBaseSeparator;
    public const char ClassSeparator = '+';

    public static string Build(string canonicalBase, IEnumerable<string> classes) =>
        $"{canonicalBase}{BaseSeparator}{string.Join(ClassSeparator, classes.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))}";

    public static bool TryRead(string key, out string canonicalBase, out IReadOnlyList<string> classes)
    {
        var at = key.IndexOf(BaseSeparator, StringComparison.Ordinal);
        if (at < 0)
        {
            canonicalBase = string.Empty;
            classes = [];
            return false;
        }

        canonicalBase = key[..at];
        classes = key[(at + 1)..].Split(ClassSeparator, StringSplitOptions.RemoveEmptyEntries);
        return true;
    }
}
