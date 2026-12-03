using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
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
