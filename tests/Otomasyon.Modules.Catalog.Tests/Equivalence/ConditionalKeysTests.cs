using Otomasyon.Modules.Catalog.Equivalence;

namespace Otomasyon.Modules.Catalog.Tests.Equivalence;

/// <summary>The keys that are conditionally equivalent (Koşullu Eşdeğer) to a key: one or two classes or the base code swapped for a partner.</summary>
public sealed class ConditionalKeysTests
{
    private static readonly ClassRelation[] Relations = [new("MUHUR-2", "MUHUR-2-TEMASSIZ"), new("MUHUR-1", "MUHUR-1-TEMASSIZ")];

    [Fact]
    public void A_class_is_swapped_for_its_partner_both_ways()
    {
        var contact = ConditionalKeys.For("6004|MUHUR-2", Relations, []);
        var contactless = ConditionalKeys.For("6004|MUHUR-2-TEMASSIZ", Relations, []);

        Assert.Equal("6004|MUHUR-2-TEMASSIZ", Assert.Single(contact).Key);
        Assert.Equal("Sınıf ilişkisi MUHUR-2 ~ MUHUR-2-TEMASSIZ", Assert.Single(contact).Reason);
        Assert.Equal("6004|MUHUR-2", Assert.Single(contactless).Key);
    }

    [Fact]
    public void The_base_code_is_swapped_for_its_conditional_alias()
    {
        var keys = ConditionalKeys.For("UC205|", [], [("UC205", "YAR205")]);

        Assert.Equal("YAR205|", Assert.Single(keys).Key);
        Assert.Equal("Ana kod eşi UC205 ~ YAR205", keys[0].Reason);
        Assert.Equal("UC205|", Assert.Single(ConditionalKeys.For("YAR205|", [], [("UC205", "YAR205")])).Key);
    }

    [Fact]
    public void At_most_two_swaps_are_made()
    {
        var keys = ConditionalKeys.For("6004|MUHUR-1+MUHUR-2", Relations, [("6004", "6004A")]);

        Assert.Equal(2, keys.Single(k => k.Key == "6004|MUHUR-1-TEMASSIZ+MUHUR-2-TEMASSIZ").Swaps);
        Assert.Equal(2, keys.Single(k => k.Key == "6004A|MUHUR-1+MUHUR-2-TEMASSIZ").Swaps);
        Assert.Equal(1, keys.Single(k => k.Key == "6004A|MUHUR-1+MUHUR-2").Swaps);
        Assert.DoesNotContain(keys, k => k.Key == "6004A|MUHUR-1-TEMASSIZ+MUHUR-2-TEMASSIZ");
        Assert.DoesNotContain(keys, k => k.Key == "6004|MUHUR-1+MUHUR-2");
    }

    [Fact]
    public void At_most_thirty_two_keys_come_back()
    {
        var relations = Enumerable.Range(0, 20).Select(i => new ClassRelation($"A{i:D2}", $"B{i:D2}")).ToArray();
        var key = EquivalenceKeyBuilder.Build("1", relations.Select(r => r.ClassA));

        Assert.Equal(ConditionalKeys.MaxKeys, ConditionalKeys.For(key, relations, []).Count);
    }

    [Fact]
    public void A_swap_that_would_repeat_a_class_already_in_the_key_is_not_made() =>
        Assert.Empty(ConditionalKeys.For("6004|MUHUR-2+MUHUR-2-TEMASSIZ", [new("MUHUR-2", "MUHUR-2-TEMASSIZ")], []));
}
