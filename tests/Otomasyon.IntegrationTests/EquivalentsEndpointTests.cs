using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>The issue's golden examples through the API with the default dictionary, and the card exceptions.</summary>
public sealed class EquivalentsEndpointTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_five_brands_ways_of_writing_a_sealed_6204_are_one_key()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var bearings = await admin.BearingsAsync();

        var skf = await bearings.CardAsync("SKF", "6204-2RSH");
        var others = new[]
        {
            await bearings.CardAsync("FAG", "6204-C-2HRS"),
            await bearings.CardAsync("NSK", "6204DDU"),
            await bearings.CardAsync("NTN", "6204LLU"),
            await bearings.CardAsync("ORS", "6204 2RS"),
        };
        var equivalents = await EquivalentsAsync(admin, skf.Id);

        Assert.Equal(ParseStatus.Parsed, skf.ParseStatus);
        Assert.All(others, o => Assert.Equal(skf.EquivalenceKey, o.EquivalenceKey));
        Assert.Equal(others.Select(o => o.Id).Order(), equivalents.Exact.Select(e => e.Id).Order());
        Assert.All(equivalents.Exact, e => Assert.Equal("Aynı anahtar", e.Reason));
    }

    [Fact]
    public async Task Clearance_grease_and_base_code_pairs_follow_the_issue()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var bearings = await admin.BearingsAsync();

        var c3 = await bearings.CardAsync("ORS", "6205 ZZ C3");
        var plain = await bearings.CardAsync("ORS", "6205 ZZ");
        var greased = await bearings.CardAsync("ORS", "6004 ZZ G100 C3");
        var ungreased = await bearings.CardAsync("NSK", "6004 ZZ C3");
        var shortThin = await bearings.CardAsync("ORS", "6806");
        var thin = await bearings.CardAsync("SKF", "61806");
        var slashed = await bearings.CardAsync("ORS", "62/22");
        var written = await bearings.CardAsync("ORS", "6222");
        var ors211 = await bearings.CardAsync("ORS", "211");
        var ball6211 = await bearings.CardAsync("ORS", "6211");

        Assert.NotEqual(c3.EquivalenceKey, plain.EquivalenceKey);
        Assert.Equal(greased.EquivalenceKey, ungreased.EquivalenceKey);
        Assert.Contains(ungreased.Id, (await EquivalentsAsync(admin, greased.Id)).Exact.Select(e => e.Id));
        Assert.Equal(shortThin.EquivalenceKey, thin.EquivalenceKey);
        Assert.NotEqual(slashed.EquivalenceKey, written.EquivalenceKey);
        Assert.NotEqual(ors211.EquivalenceKey, ball6211.EquivalenceKey);
    }

    [Fact]
    public async Task A_non_contact_seal_is_a_conditional_equivalent_and_so_is_a_conditional_base_code_pair()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var bearings = await admin.BearingsAsync();

        var contact = await bearings.CardAsync("ORS", "6007 2RS");
        var nonContact = await bearings.CardAsync("ORS", "6007 2RSL");
        var doubleRow = await bearings.CardAsync("ORS", "3206");
        var newSeries = await bearings.CardAsync("SKF", "5206");
        var seal = await EquivalentsAsync(admin, contact.Id);
        var pair = await EquivalentsAsync(admin, doubleRow.Id);

        Assert.DoesNotContain(nonContact.Id, seal.Exact.Select(e => e.Id));
        var row = Assert.Single(seal.Conditional, e => e.Id == nonContact.Id);
        Assert.StartsWith("Sınıf ilişkisi", row.Reason);
        Assert.Contains(newSeries.Id, pair.Conditional.Select(e => e.Id));
        Assert.StartsWith("Ana kod eşi", Assert.Single(pair.Conditional, e => e.Id == newSeries.Id).Reason);
    }

    [Fact]
    public async Task Card_exceptions_add_and_remove_equivalents_either_way_round()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var bearings = await admin.BearingsAsync();
        var a = await bearings.CardAsync("ORS", "6309");
        var b = await bearings.CardAsync("SKF", "6309");
        var c = await bearings.CardAsync("ORS", "KECE 45X62");
        var d = await bearings.CardAsync("ORS", "6310");

        var not = await admin.PostAsync<EquivalenceOverrideSummary>("/api/equivalence/overrides", new SaveEquivalenceOverrideRequest(b.Id, a.Id, EquivalenceOverrideKind.NotEquivalent));
        await admin.PostAsync<EquivalenceOverrideSummary>("/api/equivalence/overrides", new SaveEquivalenceOverrideRequest(a.Id, c.Id, EquivalenceOverrideKind.Equivalent, "Sahip onayı"));
        await admin.PostAsync<EquivalenceOverrideSummary>("/api/equivalence/overrides", new SaveEquivalenceOverrideRequest(d.Id, a.Id, EquivalenceOverrideKind.Conditional));
        using var again = await admin.PostAsJsonAsync("/api/equivalence/overrides", new SaveEquivalenceOverrideRequest(a.Id, b.Id, EquivalenceOverrideKind.Equivalent), Ct);
        using var self = await admin.PostAsJsonAsync("/api/equivalence/overrides", new SaveEquivalenceOverrideRequest(a.Id, a.Id, EquivalenceOverrideKind.Equivalent), Ct);
        var fromA = await EquivalentsAsync(admin, a.Id);
        var fromC = await EquivalentsAsync(admin, c.Id);
        var listed = await admin.GetFromJsonAsync<List<EquivalenceOverrideSummary>>($"/api/equivalence/overrides?productId={a.Id}", Ct);

        Assert.Equal(a.EquivalenceKey, b.EquivalenceKey);
        Assert.Equal([c.Id], fromA.Exact.Select(e => e.Id));
        Assert.Equal("Kart istisnası", fromA.Exact[0].Reason);
        Assert.Equal([d.Id], fromA.Conditional.Select(e => e.Id));
        Assert.Equal([a.Id], fromC.Exact.Select(e => e.Id));
        await BranchTests.AssertValidationAsync(again, "productBId");
        await BranchTests.AssertValidationAsync(self, "productBId");
        Assert.Equal(3, listed!.Count);
        Assert.Contains(listed, o => o.Id == not.Id && o.Kind == EquivalenceOverrideKind.NotEquivalent);

        using var removed = await admin.DeleteAsync($"/api/equivalence/overrides/{not.Id}", Ct);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Contains(b.Id, (await EquivalentsAsync(admin, a.Id)).Exact.Select(e => e.Id));
    }

    /// <summary>The search shows such a card among the exact ones; the panel showed it there and once more as conditional.</summary>
    [Fact]
    public async Task A_conditional_exception_with_the_same_key_is_listed_once_among_the_exact_ones()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var bearings = await admin.BearingsAsync();
        var a = await bearings.CardAsync("ORS", "6312");
        var sameKey = await bearings.CardAsync("SKF", "6312");
        var other = await bearings.CardAsync("ORS", "6313");
        foreach (var card in new[] { sameKey, other })
        {
            await admin.PostAsync<EquivalenceOverrideSummary>("/api/equivalence/overrides", new SaveEquivalenceOverrideRequest(a.Id, card.Id, EquivalenceOverrideKind.Conditional));
        }

        var fromA = await EquivalentsAsync(admin, a.Id);
        var fromSameKey = await EquivalentsAsync(admin, sameKey.Id);

        Assert.Equal([(sameKey.Id, "Aynı anahtar")], fromA.Exact.Select(e => (e.Id, e.Reason!)));
        Assert.Equal([(other.Id, "Kart istisnası")], fromA.Conditional.Select(e => (e.Id, e.Reason!)));
        Assert.Equal([a.Id], fromSameKey.Exact.Select(e => e.Id));
        Assert.Empty(fromSameKey.Conditional);
    }

    [Fact]
    public async Task Equivalents_are_seen_with_the_product_view_permission_alone()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var bearings = await admin.BearingsAsync();
        var card = await bearings.CardAsync("ORS", "6311");
        var (_, warehouse) = await factory.SignedInWithAsync(admin, "esdeger-depo", CatalogPermissions.ProductsView);

        using var equivalents = await warehouse.GetAsync($"/api/products/{card.Id}/equivalents", Ct);
        using var missing = await warehouse.GetAsync($"/api/products/{Guid.NewGuid()}/equivalents", Ct);
        using var dictionary = await warehouse.GetAsync("/api/affixes", Ct);

        Assert.Equal(HttpStatusCode.OK, equivalents.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, dictionary.StatusCode);
        warehouse.Dispose();
    }

    /// <summary>Review 07 I3: relations and conditional pairs are read at query time, so a change shows at once both ways.</summary>
    [Fact]
    public async Task A_new_or_removed_class_relation_or_conditional_pair_shows_on_the_equivalents_at_once()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var bearings = await admin.BearingsAsync();
        var shielded = await bearings.CardAsync("ORS", "6203 ZZ");
        var sealedCard = await bearings.CardAsync("ORS", "6203 2RS");
        var small = await bearings.CardAsync("ORS", "6303");
        var large = await bearings.CardAsync("ORS", "6403");
        var before = await EquivalentsAsync(admin, shielded.Id);

        var relation = await admin.PostAsync<ClassRelationSummary>("/api/equivalence/class-relations", new SaveClassRelationRequest("KAPAK-2", "MUHUR-2"));
        var related = await EquivalentsAsync(admin, shielded.Id);
        using (await admin.DeleteAsync($"/api/equivalence/class-relations/{relation.Id}", Ct))
        {
        }

        var unrelated = await EquivalentsAsync(admin, shielded.Id);
        var pair = await admin.PostAsync<BaseCodeAliasSummary>(
            "/api/equivalence/base-aliases", new SaveBaseCodeAliasRequest(bearings.Setup.Category.Id, "6303", "6403", BaseCodeAliasKind.Conditional));
        var paired = await EquivalentsAsync(admin, small.Id);
        using (await admin.DeleteAsync($"/api/equivalence/base-aliases/{pair.Id}", Ct))
        {
        }

        var unpaired = await EquivalentsAsync(admin, small.Id);

        Assert.DoesNotContain(sealedCard.Id, before.Conditional.Select(e => e.Id));
        Assert.Contains(sealedCard.Id, related.Conditional.Select(e => e.Id));
        Assert.DoesNotContain(sealedCard.Id, unrelated.Conditional.Select(e => e.Id));
        Assert.Contains(large.Id, paired.Conditional.Select(e => e.Id));
        Assert.DoesNotContain(large.Id, unpaired.Conditional.Select(e => e.Id));
    }

    private static async Task<ProductEquivalents> EquivalentsAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<ProductEquivalents>($"/api/products/{id}/equivalents", Ct))!;
}
