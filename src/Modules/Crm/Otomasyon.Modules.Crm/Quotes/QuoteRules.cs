using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;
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

        foreach (var (line, i) in (request.Lines ?? []).Select((l, i) => (l, i)))
        {
            foreach (var (card, j) in (line.Alternatives ?? []).Select(a => a.OrderProductId).Prepend(line.OrderProductId).Select((c, j) => (c, j)))
            {
                if (card is not null)
                {
                    Add(text, "order-card", i, j, card);
                }
            }
        }

        foreach (var (line, i) in (request.Lines ?? []).Select((l, i) => (l, i)))
        {
            foreach (var ((source, said), j) in (line.Alternatives ?? [])
                .Select(a => (a.DiscountSource, a.DiscountSourceText)).Prepend((line.DiscountSource, line.DiscountSourceText)).Select((s, j) => (s, j)))
            {
                if (source != DiscountSource.None)
                {
                    Add(text, "discount-source", i, j, (int)source, said);
                }
            }
        }

        return SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));
    }

    /// <summary>
    /// The digest of an action, with whose it is and the version it was made on: a version is never given twice, so only the same
    /// request sent again has the same one. It is stored: what goes in may never change.
    /// </summary>
    /// <param name="kind">The action.</param>
    /// <param name="userId">Whose request it is.</param>
    /// <param name="version">The version it was made on.</param>
    /// <param name="closing">How a quote is closed.</param>
    /// <param name="more">What another action needs besides, behind the rest.</param>
    public static byte[] HashOf(QuoteEventKind kind, Guid? userId, byte[] version, CloseQuoteRequest? closing = null, params ReadOnlySpan<object?> more)
    {
        var text = new StringBuilder("quote-action");
        Add(text, (int)kind, userId, Convert.ToHexString(version), (int?)closing?.Kind, (int?)closing?.LossReason, closing?.Note);
        Add(text, more);
        return SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));
    }

    /// <summary>Why a revision may not be sent on the Istanbul day <paramref name="today"/>; the lines come in their order.</summary>
    public static CrmProblem? CheckSend(DateOnly validUntil, IReadOnlyList<QuoteLine> lines, DateOnly today)
    {
        if (validUntil < today)
        {
            return new("validUntil", "Geçerlilik tarihi geçmiş; bugün ya da sonrası olmalı.");
        }

        if (lines.Count == 0)
        {
            return new("lines", "Göndermek için en az bir satır gerekli.");
        }

        var (main, alternative) = (-1, -1);
        foreach (var line in lines)
        {
            (main, alternative) = line.MainLineId is null ? (main + 1, -1) : (main, alternative + 1);
            if (line.NetPrice is null)
            {
                return new(line.MainLineId is null ? Line(main, "netPrice") : Alternative(main, alternative, "netPrice"), "Göndermek için net fiyat gerekli.");
            }
        }

        return null;
    }

    /// <summary>The base units one <paramref name="unit"/> of the card is; null when it is not the card's.</summary>
    /// <param name="card">The card.</param>
    /// <param name="unit">The unit of the line.</param>
    /// <param name="factors">The additional units of the cards.</param>
    public static decimal? FactorOf(ProductInfo card, Guid unit, IReadOnlyDictionary<Guid, IReadOnlyDictionary<Guid, decimal>> factors) =>
        unit == card.BaseUnitId ? 1m
        : factors.GetValueOrDefault(card.Id)?.TryGetValue(unit, out var factor) == true ? factor
        : null;

    /// <summary>Why a free-text line cannot be ordered as this card; null when it can.</summary>
    public static string? CheckOrderCard(ProductInfo? card, Guid unit, decimal quantity, IReadOnlyDictionary<Guid, IReadOnlyDictionary<Guid, decimal>> factors) =>
        card is null ? "Stok kartı bulunamadı."
        : FactorOf(card, unit, factors) is not { } factor ? "Bu kart satırın birimini kullanmıyor."
        : StockQuantityRules.ToBase(quantity, factor, card.BaseUnitAllowsFraction).Problem is { } wrong ? $"Satırın miktarı bu karta uymuyor: {wrong}"
        : null;

    public static CrmProblem? CheckClose(CloseQuoteRequest request) =>
        !Enum.IsDefined(request.Kind) ? new("kind", "Kaybedildi ya da Kapatıldı seçin.")
        : request.LossReason is { } reason && (request.Kind != QuoteCloseKind.Lost || !Enum.IsDefined(reason))
            ? new("lossReason", "Neden yalnız kaybedilen teklifte, listeden seçilir.")
        : TooLong("note", "Not", request.Note, QuoteLimits.Notes);

    /// <summary>The lines of a new revision: each group that has something open, in that quantity, and otherwise as it was written.</summary>
    /// <param name="lines">In their order, so that a main line comes before its alternatives.</param>
    /// <param name="open">Per main line (<see cref="QuoteOpenQuantities"/>).</param>
    public static List<QuoteLine> OpenLines(IReadOnlyList<QuoteLine> lines, IReadOnlyDictionary<Guid, decimal> open, Guid revisionId)
    {
        var copies = new List<QuoteLine>();
        var mains = new Dictionary<Guid, Guid>();
        foreach (var line in lines)
        {
            var quantity = open[line.MainLineId ?? line.Id];
            if (quantity <= 0m)
            {
                continue;
            }

            var copy = line.Copy();
            (copy.Id, copy.RevisionId, copy.LineNo, copy.Quantity) = (Guid.CreateVersion7(), revisionId, copies.Count + 1, quantity);
            mains[line.Id] = copy.Id;
            copy.MainLineId = line.MainLineId is { } main ? mains[main] : null;
            copies.Add(copy);
        }

        return copies;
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
            if (StockQuantityRules.Check(line.Quantity) is { } wrong)
            {
                return new(Line(i, "quantity"), wrong);
            }

            if (CheckOffer(
                line.Quantity, line.Description, line.Code, line.BrandName, line.DeliveryNote, line.ListPrice, line.DiscountPercent, line.NetPrice,
                line.Currency, line.VatRate) is { } problem)
            {
                return new(Line(i, problem.Field), problem.Message);
            }

            if (CheckSource(line.DiscountSource, line.DiscountSourceText) is { } wrongSource)
            {
                return new(Line(i, "discountSource"), wrongSource);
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

                if (CheckSource(other.DiscountSource, other.DiscountSourceText) is { } wrongOtherSource)
                {
                    return new(Alternative(i, j, "discountSource"), wrongOtherSource);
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

    private static string? CheckSource(DiscountSource source, string? text) =>
        !Enum.IsDefined(source) ? "İskontonun kaynağı bilinmiyor."
        : text?.Length > DiscountLimits.SourceText ? $"İskontonun kaynağı en fazla {DiscountLimits.SourceText} karakter olabilir."
        : null;

    /// <summary>Without a list price there is no discount, and only a rule has a name.</summary>
    private static (DiscountSource Source, string? Text) SourceOf(decimal? listPrice, DiscountSource source, string? text) =>
        listPrice is null ? (DiscountSource.None, null) : (source, source is DiscountSource.None or DiscountSource.Manual ? null : CrmRules.Clean(text));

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
        DiscountSource = SourceOf(line.ListPrice, line.DiscountSource, line.DiscountSourceText).Source,
        DiscountSourceText = SourceOf(line.ListPrice, line.DiscountSource, line.DiscountSourceText).Text,
        Alternatives =
        [
            .. (line.Alternatives ?? []).Select(other => other with
            {
                Description = CrmRules.Clean(other.Description) ?? string.Empty,
                DeliveryNote = CrmRules.Clean(other.DeliveryNote),
                Code = CrmRules.Clean(other.Code),
                BrandName = CrmRules.Clean(other.BrandName),
                DiscountSource = SourceOf(other.ListPrice, other.DiscountSource, other.DiscountSourceText).Source,
                DiscountSourceText = SourceOf(other.ListPrice, other.DiscountSource, other.DiscountSourceText).Text,
            }),
        ],
    };

    // Each part is written with its length in front, so no separator inside a text makes two forms look alike.
    internal static void Add(StringBuilder text, params ReadOnlySpan<object?> parts)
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
