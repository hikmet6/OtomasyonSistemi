using Otomasyon.Modules.Catalog.Persistence;

namespace Otomasyon.Modules.Catalog.Tests;

/// <summary>Setting a name fills its folded search key, clamped to the column length.</summary>
public sealed class SearchKeyTests
{
    private static readonly string Growing = string.Concat(Enumerable.Repeat("\U0001D15E", 60));

    [Fact]
    public void A_brand_name_fills_its_search_key() =>
        Assert.Equal("CAG", new Brand { Name = "Çağ" }.NameSearchKey);

    [Fact]
    public void A_unit_name_fills_its_search_key() =>
        Assert.Equal("CIFT", new Unit { Name = "Çift" }.NameSearchKey);

    [Fact]
    public void A_category_name_fills_its_search_key() =>
        Assert.Equal("ISIKLI RULMANLAR", new Category { Name = "Işıklı Rulmanlar" }.NameSearchKey);

    [Fact]
    public void A_product_name_fills_its_search_key() =>
        Assert.Equal("TIMKEN DISLI", new Product { Name = "TİMKEN dişli" }.NameSearchKey);

    [Fact]
    public void A_renamed_brand_gets_the_new_key()
    {
        var brand = new Brand { Name = "Eski" };

        brand.Name = "Yeni";

        Assert.Equal("YENI", brand.NameSearchKey);
    }

    [Fact]
    public void Keys_that_would_outgrow_their_column_are_clamped()
    {
        Assert.True(new Brand { Name = Growing }.NameSearchKey.Length <= DefinitionRules.NameLength);
        Assert.True(new Unit { Name = Growing }.NameSearchKey.Length <= DefinitionRules.NameLength);
        Assert.True(new Category { Name = Growing }.NameSearchKey.Length <= DefinitionRules.NameLength);
        Assert.True(new Product { Name = Growing + Growing }.NameSearchKey.Length <= ProductRules.NameLength);
    }
}
