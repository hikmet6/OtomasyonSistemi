using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Crm.Quotes.Pdf;

/// <summary>Makes the quote as a PDF (ADR 0031): the one door to the library.</summary>
internal interface IQuotePdf
{
    /// <summary>One quote is made at a time; the token gives up waiting for the turn.</summary>
    Task<byte[]> RenderAsync(QuotePdfModel quote, CancellationToken cancellationToken);
}

/// <summary>
/// All that is printed of a revision. What the customer must not see is not in it: the internal note, the information rates and,
/// unless the quote shows its discounts, that there is a list price at all.
/// </summary>
/// <param name="CustomerAddress">Personal data: whoever gets the file must be allowed to see it.</param>
/// <param name="PreparedBy">The name of who wrote the revision.</param>
internal sealed record QuotePdfModel(
    CompanyProfile Company,
    string Code,
    int RevisionNo,
    bool IsDraft,
    DateOnly QuoteDate,
    DateOnly ValidUntil,
    string CustomerTitle,
    string? CustomerAddress,
    string? ContactName,
    string? Subject,
    string? PaymentTerms,
    string? DeliveryTerms,
    string? Notes,
    string? GeneralTerms,
    string? BankDetails,
    string? PreparedBy,
    bool ShowDiscount,
    IReadOnlyList<QuotePdfLine> Lines)
{
    public static QuotePdfModel Of(
        Quote quote, QuoteRevision revision, IEnumerable<QuoteLine> lines, QuoteSettings settings, CompanyProfile company, string? address, string? preparedBy, bool isDraft) =>
        new(
            company, quote.Code, revision.No, isDraft, revision.QuoteDate, revision.ValidUntil, quote.PartyTitle, address, revision.ContactName, revision.Subject,
            revision.PaymentTerms, revision.DeliveryTerms, revision.Notes, settings.GeneralTerms, settings.BankDetails, preparedBy, revision.ShowDiscount,
            [.. lines.Select(l => QuotePdfLine.Of(l, revision.ShowDiscount))]);

    /// <summary>TK-000001-R2.pdf; a draft says so in its name, so it is not taken for what was sent.</summary>
    public static string FileName(string code, int revisionNo, bool isDraft) => $"{code}-R{revisionNo}{(isDraft ? "-taslak" : string.Empty)}.pdf";
}

/// <param name="NetPrice">Null only in a draft.</param>
internal sealed record QuotePdfLine(
    bool IsAlternative,
    string? Code,
    string Description,
    string? BrandName,
    decimal Quantity,
    string UnitName,
    decimal? ListPrice,
    decimal? DiscountPercent,
    decimal? NetPrice,
    string Currency,
    decimal VatRate,
    string? DeliveryNote)
{
    public static QuotePdfLine Of(QuoteLine line, bool showDiscount) => new(
        line.MainLineId is not null, line.Code, line.Description, line.BrandName, line.Quantity, line.UnitName,
        showDiscount ? line.ListPrice : null, showDiscount ? line.DiscountPercent : null, line.NetPrice, line.Currency, line.VatRate, line.DeliveryNote);
}
