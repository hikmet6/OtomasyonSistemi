using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>What stock (issue 10) and search (08) read about cards: category, storage tracking, fraction and lot flags, many at once.</summary>
public sealed class ProductInfoTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Many_cards_are_read_in_one_call_with_their_category_flags()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var bearings = await admin.PostAsync<CategorySummary>(
            "/api/categories",
            new SaveCategoryRequest(CatalogTestData.NewName("Rulman"), CatalogTestData.NewPrefix(), TracksStorageCondition: true, AllowsLotNumber: true));
        var grease = await admin.CreateCategoryAsync();
        var brand = await admin.CreateBrandAsync();
        var piece = await admin.CreateUnitAsync();
        var kilo = await admin.PostAsync<UnitSummary>("/api/units", new SaveUnitRequest(CatalogTestData.NewName("Kilogram"), "kg", AllowsFraction: true));
        var bearing = await admin.CreateProductAsync(new SaveProductRequest(bearings.Id, null, brand.Id, "6204 ZZ", null, piece.Id));
        var fat = await admin.CreateProductAsync(new SaveProductRequest(grease.Id, null, brand.Id, "GRES-1", null, kilo.Id, IsActive: false));

        await using var scope = factory.Services.CreateAsyncScope();
        var found = await scope.ServiceProvider.GetRequiredService<IProductCatalog>().FindManyAsync([bearing.Id, fat.Id, Guid.NewGuid()], Ct);

        Assert.Equal(2, found.Count);
        var b = found[bearing.Id];
        Assert.Equal((bearings.Id, true, false, true, true), (b.CategoryId, b.TracksStorageCondition, b.BaseUnitAllowsFraction, b.AllowsLotNumber, b.IsActive));
        var f = found[fat.Id];
        Assert.Equal((grease.Id, false, true, false, false), (f.CategoryId, f.TracksStorageCondition, f.BaseUnitAllowsFraction, f.AllowsLotNumber, f.IsActive));
        Assert.Equal(f, await scope.ServiceProvider.GetRequiredService<IProductCatalog>().FindAsync(fat.Id, Ct));
    }

    [Fact]
    public async Task No_ids_read_nothing()
    {
        await using var scope = factory.Services.CreateAsyncScope();

        Assert.Empty(await scope.ServiceProvider.GetRequiredService<IProductCatalog>().FindManyAsync([], Ct));
    }

    [Fact]
    public async Task The_category_lot_flag_is_saved_and_read_back()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var category = await admin.PostAsync<CategorySummary>(
            "/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Lineer"), CatalogTestData.NewPrefix(), AllowsLotNumber: true));
        var plain = await admin.CreateCategoryAsync();

        Assert.True(category.AllowsLotNumber);
        Assert.False(plain.AllowsLotNumber);
    }
}
