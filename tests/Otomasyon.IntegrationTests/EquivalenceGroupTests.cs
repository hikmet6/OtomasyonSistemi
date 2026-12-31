using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Eşdeğer Grupları: cards of a category kept by hand are made equivalent by membership.</summary>
public sealed class EquivalenceGroupTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Members_of_a_group_are_each_others_equivalents_and_only_cards_kept_by_hand_may_join()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var grease = await admin.PostAsync<CategorySummary>(
            "/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Gres"), CatalogTestData.NewPrefix(), EquivalenceMode: EquivalenceMode.Manual));
        var setup = (await admin.CreateSetupAsync()) with { Category = grease };
        var automatic = await admin.CreateSetupAsync();
        var lgmt = await admin.CreateProductAsync(setup.ProductRequest("LGMT 2/1"));
        var alvania = await admin.CreateProductAsync(setup.ProductRequest("ALVANIA EP2"));
        var bearing = await admin.CreateProductAsync(automatic.ProductRequest("6204"));

        var group = await admin.PostAsync<EquivalenceGroupSummary>("/api/equivalence/groups", new SaveEquivalenceGroupRequest("Lityum EP2 gres"));
        using var members = await admin.PutAsJsonAsync($"/api/equivalence/groups/{group.Id}/members", new SetEquivalenceGroupMembersRequest([lgmt.Id, alvania.Id]), Ct);
        using var refused = await admin.PutAsJsonAsync($"/api/equivalence/groups/{group.Id}/members", new SetEquivalenceGroupMembersRequest([lgmt.Id, bearing.Id]), Ct);
        using var duplicate = await admin.PostAsJsonAsync("/api/equivalence/groups", new SaveEquivalenceGroupRequest("lityum ep2 GRES"), Ct);
        var equivalents = await admin.GetFromJsonAsync<ProductEquivalents>($"/api/products/{lgmt.Id}/equivalents", Ct);
        var listed = Assert.Single((await admin.GetFromJsonAsync<List<EquivalenceGroupSummary>>("/api/equivalence/groups?q=lityum", Ct))!);

        Assert.Equal(HttpStatusCode.OK, members.StatusCode);
        await BranchTests.AssertValidationAsync(refused, "productIds");
        await BranchTests.AssertValidationAsync(duplicate, "name");
        Assert.Equal(ParseStatus.Manual, lgmt.ParseStatus);
        var row = Assert.Single(equivalents!.Group);
        Assert.Equal((alvania.Id, "Grup: Lityum EP2 gres"), (row.Id, row.Reason));
        Assert.Equal(2, listed.MemberCount);
    }

    /// <summary>A Değil exception wins over the group, as in the search.</summary>
    [Fact]
    public async Task A_member_an_exception_says_is_not_equivalent_is_not_listed_under_the_group()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var grease = await admin.PostAsync<CategorySummary>(
            "/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Gres"), CatalogTestData.NewPrefix(), EquivalenceMode: EquivalenceMode.Manual));
        var setup = (await admin.CreateSetupAsync()) with { Category = grease };
        var a = await admin.CreateProductAsync(setup.ProductRequest("LGEP 2/1"));
        var not = await admin.CreateProductAsync(setup.ProductRequest("ENERGREASE EP2"));
        var member = await admin.CreateProductAsync(setup.ProductRequest("MOBILUX EP2"));
        var group = await admin.PostAsync<EquivalenceGroupSummary>("/api/equivalence/groups", new SaveEquivalenceGroupRequest(CatalogTestData.NewName("EP2")));
        using var members = await admin.PutAsJsonAsync(
            $"/api/equivalence/groups/{group.Id}/members", new SetEquivalenceGroupMembersRequest([a.Id, not.Id, member.Id]), Ct);
        Assert.Equal(HttpStatusCode.OK, members.StatusCode);
        await admin.PostAsync<EquivalenceOverrideSummary>("/api/equivalence/overrides", new SaveEquivalenceOverrideRequest(a.Id, not.Id, EquivalenceOverrideKind.NotEquivalent));

        async Task<IEnumerable<Guid>> GroupOfAsync(Guid id) => (await admin.GetFromJsonAsync<ProductEquivalents>($"/api/products/{id}/equivalents", Ct))!.Group.Select(e => e.Id);

        Assert.Equal([member.Id], await GroupOfAsync(a.Id));
        Assert.Equal([member.Id], await GroupOfAsync(not.Id));
        Assert.Equal(new[] { a.Id, not.Id }.Order(), (await GroupOfAsync(member.Id)).Order());
    }

    /// <summary>As in the search, the group comes before an Eşdeğer or a Koşullu exception between two of its members.</summary>
    [Fact]
    public async Task A_member_with_an_exception_of_its_own_is_listed_once_under_the_group()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (group, cards) = await GroupAsync(admin, 3);
        using var members = await SetAsync(admin, group, cards, []);
        Assert.Equal(HttpStatusCode.OK, members.StatusCode);
        await admin.PostAsync<EquivalenceOverrideSummary>("/api/equivalence/overrides", new SaveEquivalenceOverrideRequest(cards[0], cards[1], EquivalenceOverrideKind.Conditional));
        await admin.PostAsync<EquivalenceOverrideSummary>("/api/equivalence/overrides", new SaveEquivalenceOverrideRequest(cards[0], cards[2], EquivalenceOverrideKind.Equivalent));

        var found = (await admin.GetFromJsonAsync<ProductEquivalents>($"/api/products/{cards[0]}/equivalents", Ct))!;

        Assert.Equal(new[] { cards[1], cards[2] }.Order(), found.Group.Select(e => e.Id).Order());
        Assert.Empty(found.Conditional);
        Assert.Empty(found.Exact);
    }

    /// <summary>A category no longer kept by hand leaves its cards in their groups, and they are then read by their full codes too.</summary>
    [Fact]
    public async Task A_member_with_the_same_key_is_listed_once_under_the_group()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.PostAsync<CategorySummary>(
            "/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Rulman"), CatalogTestData.NewPrefix(), EquivalenceMode: EquivalenceMode.Manual));
        var setup = (await admin.CreateSetupAsync()) with { Category = category };
        var a = await admin.CreateProductAsync(setup.ProductRequest("6204"));
        var member = await admin.CreateProductAsync(setup.ProductRequest("6204") with { BrandId = (await admin.CreateBrandAsync()).Id });
        var group = await admin.PostAsync<EquivalenceGroupSummary>("/api/equivalence/groups", new SaveEquivalenceGroupRequest(CatalogTestData.NewName("Grup")));
        using var members = await SetAsync(admin, group.Id, [a.Id, member.Id], []);
        Assert.Equal(HttpStatusCode.OK, members.StatusCode);
        using var automatic = await admin.PutAsJsonAsync(
            $"/api/categories/{category.Id}", new SaveCategoryRequest(category.Name, category.CodePrefix, RowVersion: category.RowVersion), Ct);
        Assert.Equal(HttpStatusCode.OK, automatic.StatusCode);
        await factory.RecomputeAsync();

        var found = (await admin.GetFromJsonAsync<ProductEquivalents>($"/api/products/{a.Id}/equivalents", Ct))!;

        Assert.Equal(ParseStatus.Parsed, found.Status);
        Assert.Equal([member.Id], found.Group.Select(e => e.Id));
        Assert.Empty(found.Exact);
    }

    [Fact]
    public async Task Replacing_the_members_drops_the_others_and_a_card_in_another_group_must_leave_it_first()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var oil = await admin.PostAsync<CategorySummary>(
            "/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Yağ"), CatalogTestData.NewPrefix(), EquivalenceMode: EquivalenceMode.Manual));
        var setup = (await admin.CreateSetupAsync()) with { Category = oil };
        var a = await admin.CreateProductAsync(setup.ProductRequest("ISO VG 68 A"));
        var b = await admin.CreateProductAsync(setup.ProductRequest("ISO VG 68 B"));
        var first = await admin.PostAsync<EquivalenceGroupSummary>("/api/equivalence/groups", new SaveEquivalenceGroupRequest(CatalogTestData.NewName("VG68")));
        var second = await admin.PostAsync<EquivalenceGroupSummary>("/api/equivalence/groups", new SaveEquivalenceGroupRequest(CatalogTestData.NewName("VG68")));

        using var both = await admin.PutAsJsonAsync($"/api/equivalence/groups/{first.Id}/members", new SetEquivalenceGroupMembersRequest([a.Id, b.Id]), Ct);
        using var taken = await admin.PutAsJsonAsync($"/api/equivalence/groups/{second.Id}/members", new SetEquivalenceGroupMembersRequest([a.Id]), Ct);
        using var onlyB = await admin.PutAsJsonAsync($"/api/equivalence/groups/{first.Id}/members", new SetEquivalenceGroupMembersRequest([b.Id]), Ct);
        var members = await admin.GetFromJsonAsync<List<EquivalentProduct>>($"/api/equivalence/groups/{first.Id}/members", Ct);
        using var deleted = await admin.DeleteAsync($"/api/equivalence/groups/{first.Id}", Ct);
        var afterDelete = await admin.GetFromJsonAsync<ProductEquivalents>($"/api/products/{b.Id}/equivalents", Ct);

        await BranchTests.AssertValidationAsync(taken, "productIds");
        Assert.Equal(HttpStatusCode.OK, onlyB.StatusCode);
        Assert.Equal([b.Id], members!.Select(m => m.Id));
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Empty(afterDelete!.Group);
    }

    [Fact]
    public async Task A_stale_group_edit_is_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var group = await admin.PostAsync<EquivalenceGroupSummary>("/api/equivalence/groups", new SaveEquivalenceGroupRequest(CatalogTestData.NewName("Grup")));

        using var first = await admin.PutAsJsonAsync($"/api/equivalence/groups/{group.Id}", new SaveEquivalenceGroupRequest(group.Name, "not", group.RowVersion), Ct);
        using var stale = await admin.PutAsJsonAsync($"/api/equivalence/groups/{group.Id}", new SaveEquivalenceGroupRequest(group.Name, "başka", group.RowVersion), Ct);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
    }

    /// <summary>The window sends the whole list: the card a colleague added meanwhile must not be taken out again without a word.</summary>
    [Fact]
    public async Task Members_changed_since_the_window_was_opened_refuse_the_save()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (group, cards) = await GroupAsync(admin, 4);
        using var first = await SetAsync(admin, group, [cards[0], cards[1]], []);
        using var stale = await SetAsync(admin, group, [cards[2]], []);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        await StaleEditTests.AssertStaleAsync(stale, "Grubun kartları");
        Assert.Equal([cards[0], cards[1]], await MembersAsync(admin, group));

        // Read again (the order says nothing) it is taken; a request that says nothing of what it read is too.
        using var again = await SetAsync(admin, group, [cards[1], cards[2]], [cards[1], cards[0]]);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        using var without = await SetAsync(admin, group, [cards[3]], null);
        Assert.Equal(HttpStatusCode.OK, without.StatusCode);
        Assert.Equal([cards[3]], await MembersAsync(admin, group));

        // A group a colleague deleted meanwhile is gone, not stale.
        using var deleted = await admin.DeleteAsync($"/api/equivalence/groups/{group}", Ct);
        using var gone = await SetAsync(admin, group, [cards[3]], [cards[3]]);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    /// <summary>Of saves at one moment from the same opened list one is written; a deletion among them locks nobody out.</summary>
    [Fact]
    public async Task Of_members_saved_at_the_same_moment_one_save_stands()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (group, cards) = await GroupAsync(admin, 4);
        List<Guid> stored = [];
        for (var round = 0; round < 5; round++)
        {
            var opened = stored;
            var wanted = cards.Where(c => !opened.Contains(c)).Select(c => new List<Guid> { c }).ToList();
            var answers = await Task.WhenAll(wanted.Select(w => SetAsync(admin, group, w, opened)));

            var won = Assert.Single(Enumerable.Range(0, answers.Length), i => answers[i].StatusCode == HttpStatusCode.OK);
            Assert.All(answers.Where((_, i) => i != won), a => Assert.Equal(HttpStatusCode.Conflict, a.StatusCode));
            stored = await MembersAsync(admin, group);
            Assert.Equal(wanted[won], stored);
        }

        var last = await Task.WhenAll([
            .. cards.Select(c => SetAsync(admin, group, [c], null)), admin.DeleteAsync($"/api/equivalence/groups/{group}", Ct)]);
        Assert.Equal(HttpStatusCode.NoContent, last[^1].StatusCode);
        Assert.All(last[..^1], a => Assert.Contains(a.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.NotFound }));
    }

    private static async Task<(Guid Group, List<Guid> Cards)> GroupAsync(HttpClient admin, int cards)
    {
        var grease = await admin.PostAsync<CategorySummary>(
            "/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Gres"), CatalogTestData.NewPrefix(), EquivalenceMode: EquivalenceMode.Manual));
        var setup = (await admin.CreateSetupAsync()) with { Category = grease };
        var group = await admin.PostAsync<EquivalenceGroupSummary>("/api/equivalence/groups", new SaveEquivalenceGroupRequest(CatalogTestData.NewName("Grup")));
        List<Guid> ids = [];
        for (var i = 0; i < cards; i++)
        {
            ids.Add((await admin.CreateProductAsync(setup.ProductRequest($"GRES {i}"))).Id);
        }

        return (group.Id, ids);
    }

    private static Task<HttpResponseMessage> SetAsync(HttpClient admin, Guid group, IReadOnlyList<Guid> cards, IReadOnlyList<Guid>? opened) =>
        admin.PutAsJsonAsync($"/api/equivalence/groups/{group}/members", new SetEquivalenceGroupMembersRequest(cards, opened), Ct);

    private static async Task<List<Guid>> MembersAsync(HttpClient admin, Guid group) =>
        [.. (await admin.GetFromJsonAsync<List<EquivalentProduct>>($"/api/equivalence/groups/{group}/members", Ct))!.OrderBy(m => m.Designation, StringComparer.Ordinal).Select(m => m.Id)];
}
