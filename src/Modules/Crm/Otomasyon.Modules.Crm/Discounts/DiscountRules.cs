using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;

namespace Otomasyon.Modules.Crm.Discounts;

/// <summary>Which discount of a customer a card gets, and what the form of the discounts takes.</summary>
internal static class DiscountRules
{
    public const string GeneralText = "Genel iskonto";

    private const string PercentMessage = "İskonto 0 ile 100 arasında, en çok iki ondalıklı bir sayı olmalı.";

    /// <summary>
    /// The first that there is, in this fixed order (S72): the exception of the brand; that of the category, else of the nearest one
    /// above it; the general percent. 0 % is an answer like every other. Null when the customer has no discount for the card.
    /// </summary>
    /// <param name="rules">The customer's.</param>
    /// <param name="card">The card.</param>
    /// <param name="categories">Every category.</param>
    /// <param name="brandName">What the brand of the card is called.</param>
    public static QuoteCardDiscount? Resolve(CustomerDiscount rules, ProductInfo card, IReadOnlyDictionary<Guid, CategoryReference> categories, string? brandName)
    {
        if (rules.Exceptions.Find(r => r.BrandId == card.BrandId) is { } ofBrand)
        {
            return new(card.Id, ofBrand.Percent, DiscountSource.Brand, $"Marka: {brandName ?? "—"}");
        }

        // No way up is longer than the tree has categories: a circular one ends there.
        Guid? current = card.CategoryId;
        for (var step = 0; step < categories.Count && current is { } id && categories.TryGetValue(id, out var category); step++)
        {
            if (rules.Exceptions.Find(r => r.CategoryId == id) is { } ofCategory)
            {
                return new(card.Id, ofCategory.Percent, DiscountSource.Category, $"Kategori: {category.Name}");
            }

            current = category.ParentId;
        }

        return rules.GeneralPercent is { } general ? new(card.Id, general, DiscountSource.General, GeneralText) : null;
    }

    /// <summary>The first thing wrong with the form. Whether the catalog has the brands and the categories is the caller's to look up.</summary>
    public static CrmProblem? Check(SaveCustomerDiscountsRequest request)
    {
        if (request.GeneralPercent is { } general && !QuoteMath.IsPercent(general))
        {
            return new("generalPercent", PercentMessage);
        }

        var exceptions = request.Exceptions ?? [];
        if (exceptions.Count > DiscountLimits.Exceptions)
        {
            return new("exceptions", $"Bir müşteriye en çok {DiscountLimits.Exceptions} istisna yazılabilir.");
        }

        var seen = new HashSet<(Guid?, Guid?)>();
        for (var i = 0; i < exceptions.Count; i++)
        {
            if (exceptions[i] is not { } exception)
            {
                return new("exceptions", "Boş istisna gönderilemez.");
            }

            if (exception.BrandId is null == exception.CategoryId is null)
            {
                return new(Field(i, "brandId"), "Bir marka ya da bir kategori seçin.");
            }

            if (!seen.Add((exception.BrandId, exception.CategoryId)))
            {
                return exception.BrandId is null
                    ? new(Field(i, "categoryId"), "Bu kategori için bir istisna zaten var.")
                    : new(Field(i, "brandId"), "Bu marka için bir istisna zaten var.");
            }

            if (!QuoteMath.IsPercent(exception.Percent))
            {
                return new(Field(i, "percent"), PercentMessage);
            }
        }

        return null;
    }

    public static string Field(int index, string field) => $"exceptions[{index}].{field}";
}
