using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Reporting.Stock;

/// <summary>
/// The filters of Stok Durumu and Raf İçeriği (issue 15): location, card, text (the internal code or the normalized
/// code contains it, at least two characters), brand, category with its subtree, stock for sale only; the detailed list
/// adds bin, area kind, condition, receipt days and the balances of a document area without a document; Raf İçeriği a
/// shelf letter. The names are the query string's, on the screen and in the Excel export alike.
/// </summary>
internal sealed record StockFilter(
    Guid? BranchId,
    Guid? ProductId,
    string? Text,
    Guid? BrandId,
    Guid? CategoryId,
    bool OnlyAvailable,
    Guid? BinId,
    BinKind? BinKind,
    Guid? ConditionId,
    DateOnly? ReceiptFrom,
    DateOnly? ReceiptTo,
    bool Documentless,
    string? Prefix)
{
    public const string ShortTextMessage = "Aramak için en az 2 karakter yazın.";

    /// <summary>Longest shelf letter prefix (the bins export's rule).</summary>
    public const int MaxPrefixLength = 10;

    public const string PrefixMessage = "Raf harfi yalnız A-Z harflerinden oluşur (ör. A).";

    /// <summary>Only the filters every stock report has (T2-11): location, text, brand and category; the others are not read.</summary>
    public static StockFilter ReadCards(ReportQuery query) =>
        new(query.Id("branchId"), null, CardText(query), query.Id("brandId"), query.Id("categoryId"), false, null, null, null, null, null, false, null);

    public static StockFilter Read(ReportQuery query)
    {
        var text = CardText(query);
        var receiptFrom = query.Date("receiptFrom");
        var receiptTo = query.Date("receiptTo");
        if (receiptFrom > receiptTo)
        {
            throw ReportRefusedException.Invalid("receiptTo", ReportDays.BackwardsMessage);
        }

        var prefix = query.Text("prefix") is { } letters ? CodeNormalizer.UpperTrimmed(letters) : null;
        if (prefix is not null && (prefix.Length > MaxPrefixLength || !prefix.All(char.IsAsciiLetter)))
        {
            throw ReportRefusedException.Invalid("prefix", PrefixMessage);
        }

        return new StockFilter(
            query.Id("branchId"),
            query.Id("productId"),
            text,
            query.Id("brandId"),
            query.Id("categoryId"),
            query.Flag("onlyAvailable") ?? false,
            query.Id("binId"),
            query.Enum<BinKind>("binKind"),
            query.Id("conditionId"),
            receiptFrom,
            receiptTo,
            query.Flag("documentless") ?? false,
            prefix);
    }

    private static string? CardText(ReportQuery query) =>
        query.Text("q") is { } text
            ? text.Length < ReportLimits.MinTextLength ? throw ReportRefusedException.Invalid("q", ShortTextMessage) : text
            : null;
}
