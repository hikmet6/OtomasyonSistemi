using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>The card writer: what a card save does beyond the endpoint rules (counter, base code, equivalence key).</summary>
public sealed class ProductWriterTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_category_written_without_its_counter_row_still_numbers_its_first_card()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var category = await CategoryWithoutCounterAsync();

        var product = await admin.CreateProductAsync(setup.ProductRequest("SAYAC-1") with { CategoryId = category.Id });

        Assert.Equal($"{category.CodePrefix}-000001", product.InternalCode);
    }

    [Fact]
    public async Task Two_simultaneous_first_cards_of_a_category_without_a_counter_get_different_numbers()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var category = await CategoryWithoutCounterAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(i =>
            admin.PostAsJsonAsync("/api/products", setup.ProductRequest($"SAYAC-{i}") with { CategoryId = category.Id }, Ct)));
        var codes = new List<string>();
        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            codes.Add((await response.Content.ReadFromJsonAsync<ProductSummary>(Ct))!.InternalCode);
            response.Dispose();
        }

        Assert.Equal(Enumerable.Range(1, 8).Select(n => $"{category.CodePrefix}-{n:D6}"), codes.Order());
    }

    [Fact]
    public async Task The_base_code_is_read_from_the_full_code_and_opened_when_the_category_has_none()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();

        var first = await admin.CreateProductAsync(setup.ProductRequest("6204 2RS"));
        var second = await admin.CreateProductAsync(setup.ProductRequest("6204-ZZ"));
        var baseCode = await admin.GetFromJsonAsync<BaseCodeSummary>($"/api/base-codes/{first.BaseCodeId}", Ct);

        Assert.NotNull(first.BaseCodeId);
        Assert.Equal(first.BaseCodeId, second.BaseCodeId);
        Assert.Equal(("6204", "6204", setup.Category.Id), (baseCode!.Code, baseCode.CanonicalCode, baseCode.CategoryId));
        Assert.Empty(baseCode.Values);
    }

    [Fact]
    public async Task A_chosen_base_code_must_be_the_one_the_full_code_points_to()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var other = await admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest("6205", setup.Category.Id));
        var right = await admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest("6204", setup.Category.Id));

        using var wrong = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("6204 2RS") with { BaseCodeId = other.Id }, Ct);
        var card = await admin.CreateProductAsync(setup.ProductRequest("6204 2RS") with { BaseCodeId = right.Id });

        await BranchTests.AssertValidationAsync(wrong, "baseCodeId");
        Assert.Contains("Tam kod 6204 ana kodunu gösteriyor; seçilen ana kod 6205.", await wrong.Content.ReadAsStringAsync(Ct));
        Assert.Equal(right.Id, card.BaseCodeId);
    }

    [Fact]
    public async Task A_code_with_no_readable_base_code_keeps_the_chosen_one_as_elle_or_stays_belirsiz_without_one()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var chosen = await admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest("KECE", setup.Category.Id));

        var withChoice = await admin.CreateProductAsync(setup.ProductRequest("KEÇE TAKIMI") with { BaseCodeId = chosen.Id });
        var without = await admin.CreateProductAsync(setup.ProductRequest("KEÇE TAKIMI"));

        Assert.Equal((chosen.Id, ParseStatus.Manual), (withChoice.BaseCodeId, withChoice.ParseStatus));
        Assert.Equal(((Guid?)null, ParseStatus.Ambiguous), (without.BaseCodeId, without.ParseStatus));
        Assert.Null(without.EquivalenceKey);
    }

    [Fact]
    public async Task A_card_gets_its_key_and_affixes_and_an_unknown_affix_leaves_it_belirsiz()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        await admin.CreateAffixAsync(EquivalenceTestData.Affix("ZZ", setup.Category.Id, "KAPAK-2"));
        await admin.CreateAffixAsync(EquivalenceTestData.Affix("C3", setup.Category.Id, "C3"));

        var parsed = await admin.CreateProductAsync(setup.ProductRequest("6204ZZC3"));
        var unknown = await admin.CreateProductAsync(setup.ProductRequest("6204 ZZ XY9"));
        var belirsiz = await admin.GetFromJsonAsync<List<ProductSummary>>($"/api/products?categoryId={setup.Category.Id}&parseStatus=2", Ct);

        Assert.Equal(("6204|C3+KAPAK-2", ParseStatus.Parsed), (parsed.EquivalenceKey, parsed.ParseStatus));
        Assert.Equal(["ZZ", "C3"], parsed.Affixes!.Select(a => a.Token));
        Assert.All(parsed.Affixes!, a => Assert.True(a.IsDefined));
        Assert.Equal(["KAPAK-2"], parsed.Affixes![0].Classes);
        Assert.Equal((null, ParseStatus.Ambiguous), (unknown.EquivalenceKey, unknown.ParseStatus));
        Assert.False(Assert.Single(unknown.Affixes!, a => a.Token == "XY9").IsDefined);
        Assert.Equal(parsed.BaseCodeId, unknown.BaseCodeId);
        Assert.Equal(unknown.Id, Assert.Single(belirsiz!).Id);
    }

    [Fact]
    public async Task A_card_of_a_category_kept_by_hand_is_not_read()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.PostAsync<CategorySummary>(
            "/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Gres"), CatalogTestData.NewPrefix(), EquivalenceMode: EquivalenceMode.Manual));
        var setup = (await admin.CreateSetupAsync()) with { Category = category };

        var card = await admin.CreateProductAsync(setup.ProductRequest("LGMT 2/1"));

        Assert.Equal((null, ParseStatus.Manual, (Guid?)null), (card.EquivalenceKey, card.ParseStatus, card.BaseCodeId));
        Assert.Empty(card.Affixes!);
    }

    [Fact]
    public async Task A_belt_card_opens_its_belt_base_code_and_its_options_go_into_the_key()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        using var profiles = await admin.PostAsync("/api/belt-profiles/load-defaults", null, Ct);
        var category = await admin.CreateCategoryAsync(scheme: CodeScheme.Belt);
        var setup = (await admin.CreateSetupAsync()) with { Category = category };
        await admin.CreateAffixAsync(EquivalenceTestData.Affix("PU", category.Id, "PU"));

        var card = await admin.CreateProductAsync(setup.ProductRequest("SPC 5300 Lw PU"));
        var baseCode = await admin.GetFromJsonAsync<BaseCodeSummary>($"/api/base-codes/{card.BaseCodeId}", Ct);

        Assert.Equal(("SPC5300LW|PU", ParseStatus.Parsed), (card.EquivalenceKey, card.ParseStatus));
        Assert.Equal(("SPC 5300 Lw", "SPC5300LW"), (baseCode!.Code, baseCode.CanonicalCode));
        Assert.NotNull(baseCode.Belt);
    }

    [Fact]
    public async Task Simultaneous_first_cards_of_a_new_base_code_share_one_base_code()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(i =>
            admin.PostAsJsonAsync("/api/products", setup.ProductRequest($"6310 {(i % 2 == 0 ? "ZZ" : "2RS")}"), Ct)));
        var cards = new List<ProductSummary>();
        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            cards.Add((await response.Content.ReadFromJsonAsync<ProductSummary>(Ct))!);
            response.Dispose();
        }

        Assert.Single(cards.Select(c => c.BaseCodeId).Distinct());
        var baseCodes = await admin.GetFromJsonAsync<List<BaseCodeSummary>>($"/api/base-codes?categoryId={setup.Category.Id}", Ct);
        Assert.Single(baseCodes!);
    }

    [Fact]
    public async Task A_category_switched_to_kept_by_hand_reaches_the_next_card_at_once()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync();
        var setup = (await admin.CreateSetupAsync()) with { Category = category };
        var before = await admin.CreateProductAsync(setup.ProductRequest("6204"));

        using var changed = await admin.PutAsJsonAsync(
            $"/api/categories/{category.Id}", new SaveCategoryRequest(category.Name, category.CodePrefix, EquivalenceMode: EquivalenceMode.Manual), Ct);
        var after = await admin.CreateProductAsync(setup.ProductRequest("6205"));

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(ParseStatus.Parsed, before.ParseStatus);
        Assert.Equal(ParseStatus.Manual, after.ParseStatus);
    }

    [Fact]
    public async Task A_saved_card_is_published_once_on_the_change_feed()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var feed = factory.Services.GetRequiredService<CatalogChangeFeed>();
        var saved = new List<Guid>();
        void Record(Guid id)
        {
            lock (saved)
            {
                saved.Add(id);
            }
        }

        feed.Saved += Record;
        try
        {
            var card = await admin.CreateProductAsync(setup.ProductRequest("6206"));
            using var refused = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest(string.Empty), Ct);

            Assert.Equal([card.Id], saved);
        }
        finally
        {
            feed.Saved -= Record;
        }
    }

    /// <summary>A category written straight to the database, as an import or a seed would, with no counter row.</summary>
    private async Task<Category> CategoryWithoutCounterAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var category = new Category
        {
            Id = Guid.CreateVersion7(),
            CompanyId = await scope.ServiceProvider.GetRequiredService<ICompanyDirectory>().GetCompanyIdAsync(Ct),
            Name = CatalogTestData.NewName("Sayaçsız"),
            CodePrefix = CatalogTestData.NewPrefix(),
        };
        db.Categories.Add(category);
        await db.SaveChangesAsync(Ct);
        return category;
    }
}
