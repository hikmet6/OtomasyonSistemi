namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>A key that is conditionally equivalent (Koşullu Eşdeğer) to another, why in Turkish, and how many parts were swapped (one or two).</summary>
internal sealed record ConditionalKey(string Key, string Reason, int Swaps = 1);

/// <summary>
/// The keys conditionally equivalent to a key: one or two of its parts (a class, or the base code) swapped for a
/// partner from a class relation or a conditional base code alias. At most two swaps, at most <see cref="MaxKeys"/>
/// keys; a swap that would repeat a class already in the key is not made.
/// </summary>
internal static class ConditionalKeys
{
    public const int MaxKeys = 32;

    private const int BaseSlot = -1;

    public static IReadOnlyList<ConditionalKey> For(
        string key, IReadOnlyList<ClassRelation> relations, IEnumerable<(string From, string To)> conditionalAliases)
    {
        if (!EquivalenceKeyBuilder.TryRead(key, out var canonicalBase, out var classes))
        {
            return [];
        }

        var swaps = new List<Swap>();
        foreach (var (from, to) in conditionalAliases)
        {
            if (canonicalBase == from || canonicalBase == to)
            {
                swaps.Add(new Swap(BaseSlot, canonicalBase == from ? to : from, $"Ana kod eşi {from} ~ {to}"));
            }
        }

        for (var slot = 0; slot < classes.Count; slot++)
        {
            foreach (var relation in relations)
            {
                var partner = classes[slot] == relation.ClassA ? relation.ClassB : classes[slot] == relation.ClassB ? relation.ClassA : null;
                if (partner is not null && !classes.Contains(partner))
                {
                    swaps.Add(new Swap(slot, partner, $"Sınıf ilişkisi {relation.ClassA} ~ {relation.ClassB}"));
                }
            }
        }

        var result = new List<ConditionalKey>();
        var seen = new HashSet<string>(StringComparer.Ordinal) { key };
        foreach (var swap in swaps)
        {
            Add([swap]);
        }

        for (var i = 0; i < swaps.Count; i++)
        {
            for (var j = i + 1; j < swaps.Count; j++)
            {
                if (swaps[i].Slot != swaps[j].Slot)
                {
                    Add([swaps[i], swaps[j]]);
                }
            }
        }

        return result;

        void Add(Swap[] made)
        {
            if (result.Count >= MaxKeys)
            {
                return;
            }

            var newBase = made.FirstOrDefault(s => s.Slot == BaseSlot)?.Value ?? canonicalBase;
            var newClasses = classes.Select((c, slot) => made.FirstOrDefault(s => s.Slot == slot)?.Value ?? c).ToList();
            if (newClasses.Distinct(StringComparer.Ordinal).Count() != newClasses.Count)
            {
                return;
            }

            var newKey = EquivalenceKeyBuilder.Build(newBase, newClasses);
            if (seen.Add(newKey))
            {
                result.Add(new ConditionalKey(newKey, string.Join(", ", made.Select(s => s.Reason)), made.Length));
            }
        }
    }

    private sealed record Swap(int Slot, string Value, string Reason);
}
