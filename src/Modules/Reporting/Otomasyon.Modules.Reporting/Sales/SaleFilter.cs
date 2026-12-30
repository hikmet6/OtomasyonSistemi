using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Modules.Reporting.Stock;

namespace Otomasyon.Modules.Reporting.Sales;

/// <summary>
/// The filters of the sales reports (T2-11): location and Istanbul days for all three; customer, card, brand and category
/// (with its subtree) for the pairs; category and text for the groups, where they choose groups and never cut one. Without
/// days a report reads all time. The names are the query string's, on the screen and in the Excel export alike.
/// </summary>
internal sealed record SaleFilter(
    Guid? BranchId,
    DateTimeOffset? Start,
    DateTimeOffset? End,
    Guid? PartyId,
    Guid? ProductId,
    Guid? BrandId,
    Guid? CategoryId,
    string? Text)
{
    /// <summary>Müşteri × Ürün and Ürün × Müşteri.</summary>
    public static SaleFilter Read(ReportQuery query)
    {
        var (start, end) = query.Days();
        return new SaleFilter(
            query.Id("branchId"), start, end, query.Id("partyId"), query.Id("productId"), query.Id("brandId"), query.Id("categoryId"), null);
    }

    /// <summary>Eşdeğer Grup Satışı.</summary>
    public static SaleFilter ReadGroups(ReportQuery query)
    {
        var text = query.Text("q");
        if (text is { Length: < ReportLimits.MinTextLength })
        {
            throw ReportRefusedException.Invalid("q", StockFilter.ShortTextMessage);
        }

        var (start, end) = query.Days();
        return new SaleFilter(query.Id("branchId"), start, end, null, null, null, query.Id("categoryId"), text);
    }
}
