using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Class relations, base-code pairs and rules, the class list and the parse preview.</summary>
public sealed class EquivalenceTableTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_class_relation_needs_two_dictionary_classes_is_written_in_order_and_once()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        await admin.CreateAffixAsync(EquivalenceTestData.Affix("ZQ", setup.Category.Id, "KAPAK-Q"));
        await admin.CreateAffixAsync(EquivalenceTestData.Affix("RQ", setup.Category.Id, "KAPAK-Q-TEMASSIZ"));
        await admin.CreateAffixAsync(EquivalenceTestData.Affix("AQ", setup.Category.Id, "KAPAKQ"));

        var relation = await admin.PostAsync<ClassRelationSummary>("/api/equivalence/class-relations", new SaveClassRelationRequest("kapak-q-temassiz", "KAPAK-Q"));
        var hyphen = await admin.PostAsync<ClassRelationSummary>("/api/equivalence/class-relations", new SaveClassRelationRequest("KAPAKQ", "KAPAK-Q-TEMASSIZ"));
        using var again = await admin.PostAsJsonAsync("/api/equivalence/class-relations", new SaveClassRelationRequest("KAPAK-Q", "KAPAK-Q-TEMASSIZ"), Ct);
        using var unknown = await admin.PostAsJsonAsync("/api/equivalence/class-relations", new SaveClassRelationRequest("KAPAK-Q", "YOKSINIF"), Ct);
        using var self = await admin.PostAsJsonAsync("/api/equivalence/class-relations", new SaveClassRelationRequest("KAPAK-Q", "kapak-q"), Ct);
        var classes = await admin.GetFromJsonAsync<List<EquivalenceClassInfo>>("/api/equivalence/classes", Ct);
        var listed = await admin.GetFromJsonAsync<List<ClassRelationSummary>>("/api/equivalence/class-relations?classCode=kapak-q", Ct);

        Assert.Equal(("KAPAK-Q", "KAPAK-Q-TEMASSIZ"), (relation.ClassA, relation.ClassB));
        Assert.Equal(("KAPAK-Q-TEMASSIZ", "KAPAKQ"), (hyphen.ClassA, hyphen.ClassB));
        await BranchTests.AssertValidationAsync(again, "classB");
        await BranchTests.AssertValidationAsync(unknown, "classB");
        await BranchTests.AssertValidationAsync(self, "classB");
        Assert.Contains(classes!, c => c is { Code: "KAPAK-Q", AffixCount: 1 });
        Assert.Equal([relation.Id], listed!.Select(r => r.Id));

        using var deleted = await admin.DeleteAsync($"/api/equivalence/class-relations/{relation.Id}", Ct);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
    }

    [Fact]
    public async Task A_full_base_code_pair_re_keys_its_cards_and_pairs_do_not_chain()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var card = await admin.CreateProductAsync(setup.ProductRequest("7777"));
        var before = await factory.VersionAsync();

        var alias = await admin.PostAsync<BaseCodeAliasSummary>(
            "/api/equivalence/base-aliases", new SaveBaseCodeAliasRequest(setup.Category.Id, "7777", "77-77X", BaseCodeAliasKind.Full, "deneme"));
        await factory.RecomputeAsync();
        var rekeyed = await admin.CardAsync(card.Id);
        using var chain = await admin.PostAsJsonAsync(
            "/api/equivalence/base-aliases", new SaveBaseCodeAliasRequest(setup.Category.Id, "7777X", "8888", BaseCodeAliasKind.Full), Ct);
        using var self = await admin.PostAsJsonAsync(
            "/api/equivalence/base-aliases", new SaveBaseCodeAliasRequest(setup.Category.Id, "9999", "99 99", BaseCodeAliasKind.Full), Ct);
        using var duplicate = await admin.PostAsJsonAsync(
            "/api/equivalence/base-aliases", new SaveBaseCodeAliasRequest(setup.Category.Id, "7777", "1234", BaseCodeAliasKind.Conditional), Ct);
        var conditional = await admin.PostAsync<BaseCodeAliasSummary>(
            "/api/equivalence/base-aliases", new SaveBaseCodeAliasRequest(setup.Category.Id, "5555", "5556", BaseCodeAliasKind.Conditional));
        var afterConditional = await factory.VersionAsync();
        using var reverse = await admin.PostAsJsonAsync(
            "/api/equivalence/base-aliases", new SaveBaseCodeAliasRequest(setup.Category.Id, "5556", "5555", BaseCodeAliasKind.Conditional), Ct);

        Assert.Equal(("7777", "7777X", "deneme"), (alias.FromCode, alias.ToCode, alias.Note));
        Assert.Equal("7777X|", rekeyed.EquivalenceKey);
        await BranchTests.AssertValidationAsync(chain, "toCode");
        await BranchTests.AssertValidationAsync(self, "toCode");
        await BranchTests.AssertValidationAsync(duplicate, "fromCode");
        await BranchTests.AssertValidationAsync(reverse, "fromCode");
        Assert.Equal(BaseCodeAliasKind.Conditional, conditional.Kind);
        Assert.Equal(before + 1, afterConditional);

        using var removed = await admin.DeleteAsync($"/api/equivalence/base-aliases/{alias.Id}", Ct);
        await factory.RecomputeAsync();
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal("7777|", (await admin.CardAsync(card.Id)).EquivalenceKey);
    }

    [Fact]
    public async Task A_rule_maps_whole_codes_only_and_needs_matching_digits()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var short4 = await admin.CreateProductAsync(setup.ProductRequest("6907"));
        var five = await admin.CreateProductAsync(setup.ProductRequest("61907"));

        var rule = await admin.PostAsync<BaseCodeRuleSummary>("/api/equivalence/base-rules", new SaveBaseCodeRuleRequest(setup.Category.Id, "69##", "619##"));
        await factory.RecomputeAsync();
        using var uneven = await admin.PostAsJsonAsync("/api/equivalence/base-rules", new SaveBaseCodeRuleRequest(setup.Category.Id, "68#", "618##"), Ct);
        using var same = await admin.PostAsJsonAsync("/api/equivalence/base-rules", new SaveBaseCodeRuleRequest(setup.Category.Id, "69##", "619##"), Ct);
        var listed = await admin.GetFromJsonAsync<List<BaseCodeRuleSummary>>($"/api/equivalence/base-rules?categoryId={setup.Category.Id}", Ct);

        Assert.Equal(("69##", "619##"), (rule.FromPattern, rule.ToPattern));
        Assert.Equal((await admin.CardAsync(five.Id)).EquivalenceKey, (await admin.CardAsync(short4.Id)).EquivalenceKey);
        await BranchTests.AssertValidationAsync(uneven, "toPattern");
        await BranchTests.AssertValidationAsync(same, "fromPattern");
        Assert.Equal([rule.Id], listed!.Select(r => r.Id));
    }

    [Fact]
    public async Task The_preview_reads_a_code_without_saving_it()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        await admin.CreateAffixAsync(EquivalenceTestData.Affix("ZZ", setup.Category.Id, "KAPAK-2"));

        var known = await admin.GetFromJsonAsync<DesignationPreview>(
            $"/api/equivalence/parse?categoryId={setup.Category.Id}&brandId={setup.Brand.Id}&designation={Uri.EscapeDataString("6204-ZZ")}", Ct);
        var unknown = await admin.GetFromJsonAsync<DesignationPreview>(
            $"/api/equivalence/parse?categoryId={setup.Category.Id}&designation={Uri.EscapeDataString("6204 ZZ XY9")}", Ct);
        using var noCategory = await admin.GetAsync($"/api/equivalence/parse?designation=6204", Ct);
        var prefixed = await admin.GetFromJsonAsync<DesignationPreview>(
            $"/api/equivalence/parse?categoryId={setup.Category.Id}&designation={Uri.EscapeDataString("QZ-6204")}", Ct);

        Assert.Equal((ParseStatus.Parsed, "6204", "6204|KAPAK-2", "6204"), (known!.Status, known.BaseCode, known.Key, known.DerivedCanonicalCode));
        Assert.Null(prefixed!.DerivedCanonicalCode);
        Assert.Equal(["KAPAK-2"], Assert.Single(known.Affixes).Classes);
        Assert.Equal(ParseStatus.Ambiguous, unknown!.Status);
        Assert.False(Assert.Single(unknown.Affixes, a => a.Token == "XY9").IsDefined);
        Assert.False(string.IsNullOrEmpty(unknown.Reason));
        await BranchTests.AssertValidationAsync(noCategory, "categoryId");
    }
}
