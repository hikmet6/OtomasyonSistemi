using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.Web.Ui.Crm;

public static class QuoteSettingsTexts
{
    public const string Title = "Teklif Ayarları";
    public const string Path = "/teklif-ayarlari";
}

/// <summary>The boxes of Teklif Ayarları.</summary>
public sealed class QuoteSettingsForm
{
    public decimal? ValidityDays { get; set; }

    public decimal? VatRate { get; set; }

    public string? PaymentTerms { get; set; }

    public string? DeliveryTerms { get; set; }

    public string? GeneralTerms { get; set; }

    public string? BankDetails { get; set; }

    /// <summary>What no request can carry; the server checks the rest.</summary>
    public string? DaysError => ValidityDays is { } days && days == decimal.Truncate(days) && days is >= 0 and <= QuoteLimits.ValidityDays
        ? null : $"0 ile {QuoteLimits.ValidityDays} arasında tam gün yazın.";

    public string? VatError => VatRate is null ? "KDV oranını yazın." : null;

    public static QuoteSettingsForm Of(QuoteSettingsInfo settings) => new()
    {
        ValidityDays = settings.ValidityDays, VatRate = OperationTexts.Plain(settings.VatRate), PaymentTerms = settings.PaymentTerms,
        DeliveryTerms = settings.DeliveryTerms, GeneralTerms = settings.GeneralTerms, BankDetails = settings.BankDetails,
    };

    /// <summary>What is typed, as the server keeps it; only for a form without <see cref="DaysError"/> and <see cref="VatError"/>.</summary>
    public SaveQuoteSettingsRequest Request(byte[]? version) => new(
        (int)ValidityDays!.Value, VatRate!.Value, Clean(PaymentTerms), Clean(DeliveryTerms), Clean(GeneralTerms), Clean(BankDetails), version);

    public bool SaysTheSameAs(QuoteSettingsForm other) =>
        (ValidityDays, VatRate, Clean(PaymentTerms), Clean(DeliveryTerms), Clean(GeneralTerms), Clean(BankDetails))
        == (other.ValidityDays, other.VatRate, Clean(other.PaymentTerms), Clean(other.DeliveryTerms), Clean(other.GeneralTerms), Clean(other.BankDetails));

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
