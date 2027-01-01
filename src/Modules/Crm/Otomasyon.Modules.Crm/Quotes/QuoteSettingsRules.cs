using Otomasyon.Modules.Crm.Contracts;

namespace Otomasyon.Modules.Crm.Quotes;

/// <summary>What Teklif Ayarları takes.</summary>
internal static class QuoteSettingsRules
{
    /// <summary>The form with its texts trimmed and the empty ones null, or the first thing wrong with it.</summary>
    public static (SaveQuoteSettingsRequest? Clean, CrmProblem? Problem) Check(SaveQuoteSettingsRequest request)
    {
        var clean = request with
        {
            PaymentTerms = CrmRules.Clean(request.PaymentTerms),
            DeliveryTerms = CrmRules.Clean(request.DeliveryTerms),
            GeneralTerms = CrmRules.Clean(request.GeneralTerms),
            BankDetails = CrmRules.Clean(request.BankDetails),
        };
        CrmProblem? problem =
            clean.ValidityDays is < 0 or > QuoteLimits.ValidityDays ? new("validityDays", $"Geçerlilik 0 ile {QuoteLimits.ValidityDays} gün arasında olmalı.")
            : !QuoteMath.IsVatRate(clean.VatRate) ? new("vatRate", "KDV oranı 0 ile 100 arasında, en çok iki ondalıklı bir sayı olmalı.")
            : TooLong("paymentTerms", "Ödeme koşulu", clean.PaymentTerms, QuoteLimits.Terms)
                ?? TooLong("deliveryTerms", "Teslim koşulu", clean.DeliveryTerms, QuoteLimits.Terms)
                ?? TooLong("generalTerms", "Genel koşullar", clean.GeneralTerms, QuoteLimits.Notes)
                ?? TooLong("bankDetails", "Banka bilgileri", clean.BankDetails, QuoteLimits.Notes);
        return problem is null ? (clean, null) : (null, problem);
    }

    private static CrmProblem? TooLong(string field, string label, string? text, int limit) =>
        text?.Length > limit ? new(field, $"{label} en fazla {limit} karakter olabilir.") : null;
}
