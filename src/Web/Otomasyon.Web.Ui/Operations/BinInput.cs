using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>
/// What a bin box of a form reads (issue 11, the same reading as Raf Sorgula): a label as written, or a bare code (a shelf,
/// or an area such as "gelenler") made into the label of the form's location, so it never picks a bin of another location.
/// </summary>
public static class BinInput
{
    public const string UnreadableLabel = "Raf etiketi okunamadı; etiket B:LOKASYON:RAF biçiminde olmalı (ör. B:MAGAZA:AB01).";

    public const string NoLocation = "Önce lokasyonu seçin ya da etiketi B:LOKASYON:RAF biçiminde yazın.";

    public const string OtherLocation = "Bu raf seçili lokasyonda değil; lokasyonlar arası taşıma Transfer ile yapılır.";

    /// <summary>
    /// Whether a bin just read is handed to the form: another bin, or the same one in another state (its count ended or
    /// began, it became passive), so a form never keeps refusing a shelf for what it was when first read.
    /// </summary>
    public static bool IsNews(BinInfo? held, BinInfo? read) => held != read;

    /// <summary>The label to resolve, or the message to show; both null for an empty box.</summary>
    public static (string? Label, string? Error) Read(string? text, string? branchCode)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return (null, null);
        }

        if (BinLabel.TryParse(trimmed, out var labelBranch, out var binCode))
        {
            return branchCode is not null && labelBranch != branchCode
                ? (null, OtherLocation)
                : (BinLabel.Format(labelBranch, binCode), null);
        }

        if (trimmed.Contains(':', StringComparison.Ordinal))
        {
            return (null, UnreadableLabel);
        }

        return branchCode is null ? (null, NoLocation) : (BinLabel.Format(branchCode, trimmed.ToUpperInvariant()), null);
    }
}
