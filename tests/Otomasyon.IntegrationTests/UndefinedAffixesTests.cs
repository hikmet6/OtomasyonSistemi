using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>The Tanımsız Ekler queue: counted per root, position and text; adding the entry takes the cards out of it.</summary>
public sealed class UndefinedAffixesTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_unknown_affix_is_queued_with_its_cards_and_adding_it_to_the_dictionary_clears_it()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var other = await admin.CreateBrandAsync();
        var first = await admin.CreateProductAsync(setup.ProductRequest("6204 QX7"));
        await admin.CreateProductAsync(setup.ProductRequest("6205 QX7") with { BrandId = other.Id });
        await admin.CreateProductAsync(setup.ProductRequest("6206 QX7 QX7"));

        var queue = await QueueAsync(admin, setup.Category.Id);
        var entry = Assert.Single(queue, u => u.Token == "QX7");
        var status = await admin.GetFromJsonAsync<EquivalenceStatus>("/api/equivalence/status", Ct);

        Assert.Equal((AffixPosition.Suffix, setup.Category.Id, setup.Category.Name, 3), (entry.Position, entry.RootCategoryId, entry.RootCategoryName, entry.CardCount));
        Assert.Equal(["6204 QX7", "6205 QX7", "6206 QX7 QX7"], entry.Examples);
        Assert.Equal(new[] { setup.Brand.Name, other.Name }.Order(StringComparer.Ordinal), entry.Brands);
        Assert.True(status!.UndefinedAffixes >= 1);

        await admin.CreateAffixAsync(EquivalenceTestData.Affix("QX7", setup.Category.Id));
        await factory.RecomputeAsync();

        Assert.DoesNotContain(await QueueAsync(admin, setup.Category.Id), u => u.Token == "QX7");
        Assert.Equal(ParseStatus.Parsed, (await admin.CardAsync(first.Id)).ParseStatus);
    }

    [Fact]
    public async Task The_queue_is_filtered_by_text()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        await admin.CreateProductAsync(setup.ProductRequest("6304 KV8"));
        await admin.CreateProductAsync(setup.ProductRequest("6305 JW4"));

        var filtered = await admin.GetFromJsonAsync<List<UndefinedAffix>>($"/api/affixes/undefined?rootCategoryId={setup.Category.Id}&q=kv", Ct);

        Assert.Equal(["KV8"], filtered!.Select(u => u.Token));
    }

    /// <summary>
    /// Review 07 domain I1 and I2: a part that splits two ways is queued whole, and a card whose base code reads two
    /// ways is counted apart and opens no base code.
    /// </summary>
    [Fact]
    public async Task A_part_split_two_ways_is_queued_whole_and_a_base_code_read_two_ways_is_counted_apart()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        await admin.CreateAffixAsync(EquivalenceTestData.Affix("Z", setup.Category.Id, "KAPAK-1"));
        await admin.CreateAffixAsync(EquivalenceTestData.Affix("ZZ", setup.Category.Id, "KAPAK-2"));
        await admin.CreateAffixAsync(EquivalenceTestData.Affix("NR", setup.Category.Id, "SEGMAN"));
        await admin.CreateAffixAsync(EquivalenceTestData.Affix("ZNR", setup.Category.Id, "KAPAK-1", "SEGMAN"));
        await admin.CreateAffixAsync(EquivalenceTestData.Affix("RS", setup.Category.Id, "MUHUR-1"));
        await admin.CreateAffixAsync(EquivalenceTestData.Affix("2RS", setup.Category.Id, "MUHUR-2"));
        var before = (await admin.GetFromJsonAsync<EquivalenceStatus>("/api/equivalence/status", Ct))!;

        var snapRing = await admin.CreateProductAsync(setup.ProductRequest("6305ZZNR"));
        var twoWays = await admin.CreateProductAsync(setup.ProductRequest("6082RS"));
        var queue = await QueueAsync(admin, setup.Category.Id);
        var after = (await admin.GetFromJsonAsync<EquivalenceStatus>("/api/equivalence/status", Ct))!;

        Assert.Equal(ParseStatus.Ambiguous, snapRing.ParseStatus);
        Assert.Equal(1, Assert.Single(queue, u => u.Token == "ZZNR").CardCount);
        Assert.Equal((ParseStatus.Ambiguous, null), (twoWays.ParseStatus, twoWays.BaseCodeId));
        Assert.Equal(before.AmbiguousCards + 1, after.AmbiguousCards);
    }

    /// <summary>
    /// Fix-round review N3: a base code that reads two ways stays Belirsiz and counted even when the card has a base code;
    /// only a code with no readable base code at all is Elle when one is chosen.
    /// </summary>
    [Fact]
    public async Task A_card_whose_base_code_reads_two_ways_stays_ambiguous_with_a_chosen_base_code()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        await admin.CreateAffixAsync(EquivalenceTestData.Affix("RS", setup.Category.Id, "MUHUR-1"));
        await admin.CreateAffixAsync(EquivalenceTestData.Affix("2RS", setup.Category.Id, "MUHUR-2"));
        var chosen = await admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest("6082", setup.Category.Id));
        var before = (await admin.GetFromJsonAsync<EquivalenceStatus>("/api/equivalence/status", Ct))!;

        var twoWays = await admin.CreateProductAsync(setup.ProductRequest("6082RS") with { BaseCodeId = chosen.Id });
        var noDigits = await admin.CreateProductAsync(setup.ProductRequest("KECE") with { BaseCodeId = chosen.Id });
        var after = (await admin.GetFromJsonAsync<EquivalenceStatus>("/api/equivalence/status", Ct))!;

        Assert.Equal((ParseStatus.Ambiguous, chosen.Id), (twoWays.ParseStatus, twoWays.BaseCodeId));
        Assert.Equal(ParseStatus.Manual, noDigits.ParseStatus);
        Assert.Equal(before.AmbiguousCards + 1, after.AmbiguousCards);
    }

    /// <summary>
    /// Fix-round review N4: "Sözlüğe ekle" fills in the cards' own subcategory when they share one, so the entry is not
    /// added at the root by default; cards in several subcategories leave it to the root.
    /// </summary>
    [Fact]
    public async Task An_entry_names_the_cards_own_category_when_they_share_one()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var first = await admin.CreateCategoryAsync(parentId: setup.Category.Id);
        var second = await admin.CreateCategoryAsync(parentId: setup.Category.Id);
        await admin.CreateProductAsync(setup.ProductRequest("6204 QV1") with { CategoryId = first.Id });
        await admin.CreateProductAsync(setup.ProductRequest("6205 QV1") with { CategoryId = first.Id });
        await admin.CreateProductAsync(setup.ProductRequest("6204 QV2") with { CategoryId = first.Id });
        await admin.CreateProductAsync(setup.ProductRequest("6205 QV2") with { CategoryId = second.Id });

        var queue = await QueueAsync(admin, setup.Category.Id);
        var one = Assert.Single(queue, u => u.Token == "QV1");
        var several = Assert.Single(queue, u => u.Token == "QV2");

        Assert.Equal((first.Id, first.Name, setup.Category.Id), (one.CategoryId, one.CategoryName, one.RootCategoryId));
        Assert.Equal((null, null, setup.Category.Id), (several.CategoryId, several.CategoryName, several.RootCategoryId));
    }

    private static async Task<List<UndefinedAffix>> QueueAsync(HttpClient admin, Guid root) =>
        (await admin.GetFromJsonAsync<List<UndefinedAffix>>($"/api/affixes/undefined?rootCategoryId={root}", Ct))!;
}
