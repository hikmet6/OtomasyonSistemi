using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Search;
using Otomasyon.Modules.Catalog.Tests.Equivalence;
using static Otomasyon.Modules.Catalog.Tests.Equivalence.TestDictionary;

namespace Otomasyon.Modules.Catalog.Tests.Search;

/// <summary>
/// The index's data under refreshes that race (review 08 I3): a new dictionary reads the Belirsiz cards again, and of
/// two refreshes of the definitions or of a base code the one that read later wins.
/// </summary>
public sealed class SearchIndexDataTests
{
    /// <summary>6082RS reads two ways (608 · 2RS and 6082 · RS); RS's class is what changes between the versions.</summary>
    private static EquivalenceDictionary Words(long version, string rs) =>
        new TestDictionary().Suffix("2RS", "MUHUR-2").Suffix("RS", rs).Build(version);

    private static IndexDefinitions Definitions(SearchIndexData data, EquivalenceDictionary dictionary, string brandName = "ORS") =>
        new(
            dictionary,
            data.Categories,
            new Dictionary<Guid, BrandInfo>(data.Brands) { [ORS] = new BrandInfo(ORS, brandName, true) },
            data.Units,
            [],
            new Dictionary<Guid, string>(),
            new Dictionary<Guid, Guid>());

    [Fact]
    public void A_new_dictionary_reads_the_Olasi_keys_of_a_Belirsiz_card_again()
    {
        var world = new SearchWorld(Words(1, "MUHUR-1"));
        var card = world.Card("6082RS", SabitBilyali, ORS);
        Assert.Contains("6082|MUHUR-1", card.TentativeKeys);

        Assert.True(world.Data.Apply(Definitions(world.Data, Words(2, "MUHUR-X")), ticket: 10));

        var row = world.Data.Card(card.Id)!;
        Assert.Equal(["6082|MUHUR-X", "608|MUHUR-2"], row.TentativeKeys.Order(StringComparer.Ordinal));
        Assert.Contains(card.Id, world.Data.ByTentativeKey(Rulman, "6082|MUHUR-X"));
        Assert.Empty(world.Data.ByTentativeKey(Rulman, "6082|MUHUR-1"));
        Assert.Equal(0, world.Data.Signature().StaleReadings);
    }

    [Fact]
    public void A_card_read_with_the_dictionary_before_a_refresh_is_read_again_when_it_is_put_in()
    {
        var old = Words(1, "MUHUR-1");
        var world = new SearchWorld(old);
        var card = world.Card("6082RS", SabitBilyali, ORS);
        world.Data.Apply(Definitions(world.Data, Words(2, "MUHUR-X")), ticket: 10);

        // A card refresh that read the old dictionary writes after the definitions refresh swapped the new one in.
        world.Data.Upsert(card with { Name = "Yeniden" }, ticket: 20);

        var row = world.Data.Card(card.Id)!;
        Assert.Equal("Yeniden", row.Name);
        Assert.Contains("6082|MUHUR-X", row.TentativeKeys);
        Assert.Equal(0, world.Data.Signature().StaleReadings);
    }

    [Fact]
    public void A_definitions_refresh_that_read_earlier_does_not_overwrite_one_that_read_later()
    {
        var world = new SearchWorld(Words(1, "MUHUR-1"));
        var newer = Words(3, "MUHUR-X");

        Assert.True(world.Data.Apply(Definitions(world.Data, newer, "ORS Yeni"), ticket: 30));
        Assert.False(world.Data.Apply(Definitions(world.Data, Words(2, "MUHUR-1"), "ORS Eski"), ticket: 20));

        Assert.Same(newer, world.Data.Dictionary);
        Assert.Equal("ORS Yeni", world.Data.Brands[ORS].Name);
    }

    [Fact]
    public void A_full_read_of_the_base_codes_keeps_a_base_code_read_later_on_its_own()
    {
        var data = new SearchWorld().Data;
        var id = Guid.NewGuid();
        var later = new BaseRow(id, SabitBilyali, "6204", "6204", 20, 47, 14, null, null);
        var earlier = later with { Bore = null, Outer = null, Width = null };
        var other = new BaseRow(Guid.NewGuid(), SabitBilyali, "6205", "6205", 25, 52, 15, null, null);

        data.SetBase(later, ticket: 20);
        data.SetBases([earlier, other], ticket: 10);
        data.SetBases([earlier], ticket: 5);

        Assert.Equal(later, data.Base(id));
        Assert.Equal(other, data.Base(other.Id));
        Assert.Contains(id, data.BasesBySize(20, 47));
    }
}
