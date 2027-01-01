using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Discounts;
using Otomasyon.Modules.Crm.Persistence;

namespace Otomasyon.Modules.Crm.Tests;

/// <summary>The fixed order of a customer's discounts (CRM-11, ADR 0030), and what the form takes.</summary>
public sealed class DiscountRulesTests
{
    private static readonly Guid Skf = Guid.NewGuid();
    private static readonly Guid Fag = Guid.NewGuid();
    private static readonly Guid Bearings = Guid.NewGuid();
    private static readonly Guid Ball = Guid.NewGuid();
    private static readonly Guid Deep = Guid.NewGuid();

    private static readonly Dictionary<Guid, CategoryReference> Tree = new()
    {
        [Bearings] = new("Rulman", null), [Ball] = new("Bilyalı", Bearings), [Deep] = new("Sabit bilyalı", Ball),
    };

    [Fact]
    public void A_brand_goes_before_the_general_percent()
    {
        var rules = Rules(10, (Skf, null, 5));

        Assert.Equal((5m, DiscountSource.Brand, "Marka: SKF"), Said(rules, Skf, Deep));
        Assert.Equal((10m, DiscountSource.General, "Genel iskonto"), Said(rules, Fag, Deep));
    }

    [Fact]
    public void A_brand_goes_before_a_category_however_near()
    {
        var rules = Rules(null, (null, Deep, 20), (Skf, null, 5));

        Assert.Equal(DiscountSource.Brand, Said(rules, Skf, Deep)!.Value.Source);
        Assert.Equal((20m, DiscountSource.Category, "Kategori: Sabit bilyalı"), Said(rules, Fag, Deep));
    }

    [Fact]
    public void A_category_takes_its_own_exception_or_that_of_the_nearest_one_above_it()
    {
        var rules = Rules(1, (null, Bearings, 30), (null, Ball, 20));

        Assert.Equal((20m, DiscountSource.Category, "Kategori: Bilyalı"), Said(rules, Skf, Deep));
        Assert.Equal((20m, DiscountSource.Category, "Kategori: Bilyalı"), Said(rules, Skf, Ball));
        Assert.Equal((30m, DiscountSource.Category, "Kategori: Rulman"), Said(rules, Skf, Bearings));
        Assert.Equal(DiscountSource.General, Said(rules, Skf, Guid.NewGuid())!.Value.Source);
    }

    [Fact]
    public void Zero_is_an_answer_and_no_rule_is_none()
    {
        Assert.Equal((0m, DiscountSource.Brand, "Marka: SKF"), Said(Rules(10, (Skf, null, 0)), Skf, Deep));
        Assert.Equal((0m, DiscountSource.Category, "Kategori: Bilyalı"), Said(Rules(10, (null, Ball, 0), (null, Bearings, 30)), Skf, Deep));
        Assert.Null(Said(Rules(null, (Fag, null, 5)), Skf, Deep));
    }

    [Fact]
    public void Categories_in_a_circle_end()
    {
        var (one, two) = (Guid.NewGuid(), Guid.NewGuid());
        var circle = new Dictionary<Guid, CategoryReference> { [one] = new("A", two), [two] = new("B", one) };

        Assert.Equal(DiscountSource.General, DiscountRules.Resolve(Rules(10), Card(Skf, one), circle, "SKF")!.Source);
    }

    [Fact]
    public void The_form_is_refused_at_its_box()
    {
        static string? Field(decimal? general, params SaveCustomerDiscountException[] exceptions) => DiscountRules.Check(new(general, exceptions))?.Field;

        Assert.Null(Field(null));
        Assert.Null(Field(100, new(Skf, null, 0), new(null, Ball, 12.34m), new(Fag, null, 100)));
        Assert.Equal("generalPercent", Field(100.01m));
        Assert.Equal("generalPercent", Field(-1));
        Assert.Equal("generalPercent", Field(1.234m));
        Assert.Equal("exceptions[0].brandId", Field(1, new SaveCustomerDiscountException(null, null, 1)));
        Assert.Equal("exceptions[0].brandId", Field(1, new SaveCustomerDiscountException(Skf, Ball, 1)));
        Assert.Equal("exceptions[1].brandId", Field(1, new(Skf, null, 1), new(Skf, null, 2)));
        Assert.Equal("exceptions[1].categoryId", Field(1, new(null, Ball, 1), new(null, Ball, 2)));
        Assert.Equal("exceptions[1].percent", Field(1, new(Skf, null, 1), new(Fag, null, 101)));
        Assert.Equal("exceptions", Field(1, [.. Enumerable.Range(0, DiscountLimits.Exceptions + 1).Select(_ => new SaveCustomerDiscountException(Guid.NewGuid(), null, 1))]));
    }

    private static (decimal Percent, DiscountSource Source, string Text)? Said(CustomerDiscount rules, Guid brand, Guid category) =>
        DiscountRules.Resolve(rules, Card(brand, category), Tree, brand == Skf ? "SKF" : "FAG") is { } found ? (found.Percent, found.Source, found.SourceText) : null;

    private static ProductInfo Card(Guid brand, Guid category) => new(Guid.NewGuid(), "RLM-1", "6204", "6204", brand, Guid.NewGuid(), TrackingType.None, true, category);

    private static CustomerDiscount Rules(decimal? general, params (Guid? Brand, Guid? Category, decimal Percent)[] exceptions)
    {
        var rules = new CustomerDiscount { GeneralPercent = general };
        rules.Exceptions.AddRange(exceptions.Select(e => new CustomerDiscountRule { BrandId = e.Brand, CategoryId = e.Category, Percent = e.Percent }));
        return rules;
    }
}
