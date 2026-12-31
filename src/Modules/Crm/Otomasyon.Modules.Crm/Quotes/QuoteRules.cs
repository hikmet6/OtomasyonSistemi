using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Crm.Quotes;

/// <summary>What the form of a quote asks for, without the database.</summary>
internal static class QuoteRules
{
    public const string TooManyLinesMessage = "Bir teklifte alternatifler dahil en çok 200 satır olabilir.";

    /// <summary>TK-000001.</summary>
    public static string CodeFor(long number) => $"TK-{number.ToString("D6", CultureInfo.InvariantCulture)}";

    public static string Line(int index, string field) => $"lines[{index}].{field}";

    public static string Alternative(int line, int index, string field) => $"lines[{line}].alternatives[{index}].{field}";

    /// <summary>Whether the lines are lines at all: asked first, because the digest and every other check walks them.</summary>
    public static CrmProblem? CheckShape(SaveQuoteRequest request)
    {
        var lines = request.Lines ?? [];
        var count = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i] is not { } line)
            {
                return new("lines", "Boş satır gönderilemez.");
            }

            var alternatives = line.Alternatives ?? [];
            for (var j = 0; j < alternatives.Count; j++)
            {
                if (alternatives[j] is not { } alternative)
                {
                    return new(Line(i, "alternatives"), "Boş satır gönderilemez.");
                }

                if (alternative.Alternatives is { Count: > 0 })
                {
                    return new(Alternative(i, j, "alternatives"), "Alternatif kalemin alternatifi olamaz.");
                }
            }

            count += 1 + alternatives.Count;
        }

        return count > QuoteLimits.Lines ? new("lines", TooManyLinesMessage) : null;
    }

    /// <summary>
    /// The digest of a form without its key and version: the same key with the same form answers the first quote. It is stored:
    /// what goes in may never change; a later field is added behind the others, and only when it is filled.
    /// </summary>
    public static byte[] HashOf(SaveQuoteRequest request)
    {
        var text = new StringBuilder("quote");
        Add(text, request.PartyId, request.QuoteDate, request.ValidUntil, request.ContactId, request.Subject, request.PaymentTerms, request.DeliveryTerms,
            request.Notes, request.InternalNote, request.ShowDiscount, request.InfoRateUsd, request.InfoRateEur, request.Lines?.Count ?? 0);
        foreach (var line in request.Lines ?? [])
        {
            Add(text, line.ProductId, line.Description, line.Quantity, line.UnitId, line.ListPrice, line.DiscountPercent, line.NetPrice, line.Currency,
                line.VatRate, line.DeliveryNote, line.Code, line.BrandName, line.Alternatives?.Count ?? 0);
            foreach (var other in line.Alternatives ?? [])
            {
                Add(text, other.ProductId, other.Description, other.ListPrice, other.DiscountPercent, other.NetPrice, other.Currency, other.VatRate,
                    other.DeliveryNote, other.Code, other.BrandName);
            }
        }

        return SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));
    }

    /// <summary>
    /// The form with its texts trimmed and the empty ones null, or the first thing wrong with it. The customer, the person, the
    /// cards and the units are the caller's to look up.
    /// </summary>
    public static (SaveQuoteRequest? Clean, CrmProblem? Problem) Check(SaveQuoteRequest request)
    {
        var clean = request with
        {
            Subject = CrmRules.Clean(request.Subject),
            PaymentTerms = CrmRules.Clean(request.PaymentTerms),
            DeliveryTerms = CrmRules.Clean(request.DeliveryTerms),
            Notes = CrmRules.Clean(request.Notes),
            InternalNote = CrmRules.Clean(request.InternalNote),
            Lines = [.. (request.Lines ?? []).Select(Clean)],
        };

        var problem = CheckHeader(clean) ?? CheckLines(clean.Lines);
        return problem is null ? (clean, null) : (null, problem);
    }

    private static CrmProblem? CheckHeader(SaveQuoteRequest quote) =>
        ReportDays.Outside(quote.QuoteDate) ? new("quoteDate", ReportDays.RangeMessage)
        : ReportDays.Outside(quote.ValidUntil) ? new("validUntil", ReportDays.RangeMessage)
        : quote.ValidUntil < quote.QuoteDate ? new("validUntil", "Geçerlilik tarihi teklif tarihinden önce olamaz.")
        : TooLong("subject", "Konu", quote.Subject, QuoteLimits.Subject)
            ?? TooLong("paymentTerms", "Ödeme koşulu", quote.PaymentTerms, QuoteLimits.Terms)
            ?? TooLong("deliveryTerms", "Teslim koşulu", quote.DeliveryTerms, QuoteLimits.Terms)
            ?? TooLong("notes", "Not", quote.Notes, QuoteLimits.Notes)
            ?? TooLong("internalNote", "İç not", quote.InternalNote, QuoteLimits.Notes)
            ?? CheckRate("infoRateUsd", quote.InfoRateUsd)
            ?? CheckRate("infoRateEur", quote.InfoRateEur);

    private static CrmProblem? CheckLines(IReadOnlyList<SaveQuoteLine> lines)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (CheckQuantity(line.Quantity) is { } wrong)
            {
                return new(Line(i, "quantity"), wrong);
            }

            if (CheckOffer(
                line.Quantity, line.Description, line.Code, line.BrandName, line.DeliveryNote, line.ListPrice, line.DiscountPercent, line.NetPrice,
                line.Currency, line.VatRate) is { } problem)
            {
                return new(Line(i, problem.Field), problem.Message);
            }

            for (var j = 0; j < line.Alternatives!.Count; j++)
            {
                var other = line.Alternatives[j];
                if (CheckOffer(
                    line.Quantity, other.Description, other.Code, other.BrandName, other.DeliveryNote, other.ListPrice, other.DiscountPercent, other.NetPrice,
                    other.Currency, other.VatRate) is { } wrongOther)
                {
                    return new(Alternative(i, j, wrongOther.Field), wrongOther.Message);
                }
            }
        }

        var totals = QuoteMath.Totals(lines.Select(l => new QuoteAmountLine(l.Quantity, l.ListPrice, l.NetPrice, l.Currency, l.VatRate)));
        return QuoteMath.Fit(totals) ? null : new("lines", "Teklifin toplamı çok büyük.");
    }

    /// <summary>What a main line and an alternative share: the text, the price, the currency and the VAT.</summary>
    private static CrmProblem? CheckOffer(
        decimal quantity, string description, string? code, string? brand, string? deliveryNote, decimal? listPrice, decimal? discount, decimal? netPrice,
        string currency, decimal vatRate)
    {
        if (description.Length is 0 or > QuoteLimits.Description)
        {
            return new("description", $"Açıklama gerekli ve en fazla {QuoteLimits.Description} karakter olabilir.");
        }

        if ((TooLong("code", "Kod", code, QuoteLimits.Code)
            ?? TooLong("brandName", "Marka", brand, QuoteLimits.Name)
            ?? TooLong("deliveryNote", "Teslim bilgisi", deliveryNote, QuoteLimits.DeliveryNote)) is { } text)
        {
            return text;
        }

        if (!QuoteMath.Currencies.Contains(currency))
        {
            return new("currency", $"Para birimi {string.Join(", ", QuoteMath.Currencies)} olmalı.");
        }

        if (!QuoteMath.IsVatRate(vatRate))
        {
            return new("vatRate", "KDV oranı 0 ile 100 arasında, en çok iki ondalıklı bir sayı olmalı.");
        }

        return (QuoteMath.CheckPrice(listPrice, discount, netPrice) ?? QuoteMath.CheckAmount(quantity, listPrice, netPrice)) is { } price
            ? new(price.Field, price.Message)
            : null;
    }

    private static string? CheckQuantity(decimal quantity) =>
        QuoteMath.IsQuantity(quantity) ? null
        : quantity <= 0 ? "Miktar sıfırdan büyük olmalı."
        : quantity > QuoteMath.MaxQuantity ? "Miktar çok büyük."
        : "Miktar en çok üç ondalık olabilir.";

    private static CrmProblem? CheckRate(string field, decimal? rate) =>
        rate is { } typed && !QuoteMath.IsRate(typed) ? new(field, "Kur sıfırdan büyük, en çok altı ondalıklı bir sayı olmalı.") : null;

    private static CrmProblem? TooLong(string field, string label, string? text, int limit) =>
        text?.Length > limit ? new(field, $"{label} en fazla {limit} karakter olabilir.") : null;

    private static SaveQuoteLine Clean(SaveQuoteLine line) => line with
    {
        Description = CrmRules.Clean(line.Description) ?? string.Empty,
        DeliveryNote = CrmRules.Clean(line.DeliveryNote),
        Code = CrmRules.Clean(line.Code),
        BrandName = CrmRules.Clean(line.BrandName),
        Alternatives =
        [
            .. (line.Alternatives ?? []).Select(other => other with
            {
                Description = CrmRules.Clean(other.Description) ?? string.Empty,
                DeliveryNote = CrmRules.Clean(other.DeliveryNote),
                Code = CrmRules.Clean(other.Code),
                BrandName = CrmRules.Clean(other.BrandName),
            }),
        ],
    };

    // Each part is written with its length in front, so no separator inside a text makes two forms look alike.
    private static void Add(StringBuilder text, params ReadOnlySpan<object?> parts)
    {
        foreach (var part in parts)
        {
            var written = part switch
            {
                null => null,
                string value => value,
                Guid id => id.ToString("N"),
                decimal number => number.ToString("0.############################", CultureInfo.InvariantCulture),
                int number => number.ToString(CultureInfo.InvariantCulture),
                DateOnly day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                bool flag => flag ? "1" : "0",
                _ => throw new ArgumentException($"No text for {part.GetType().Name}.", nameof(parts)),
            };
            text.Append('|').Append(written is null ? "~" : $"{written.Length}:{written}");
        }
    }
}
