using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.Web.Ui.Inventory;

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
    /// began, it became passive), so a form never keeps refusing a shelf for what it was when first read. Its version is not
    /// asked: a form that takes the same shelf for another drops what it keeps, also a sent picking without an answer.
    /// </summary>
    public static bool IsNews(BinInfo? held, BinInfo? read) => WithoutVersion(held) != WithoutVersion(read);

    private static BinInfo? WithoutVersion(BinInfo? bin) => bin is null ? null : bin with { RowVersion = null };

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
                : (BinLabel.Format(labelBranch, CodeOf(binCode)), null);
        }

        if (trimmed.Contains(':', StringComparison.Ordinal))
        {
            return (null, UnreadableLabel);
        }

        return branchCode is null ? (null, NoLocation) : (BinLabel.Format(branchCode, CodeOf(trimmed)), null);
    }

    /// <summary>
    /// The code of the area whose Turkish name this is, the name its box shows ("Hasarlı" is HASARLI); any other text is a shelf's code,
    /// in capitals.
    /// </summary>
    private static string CodeOf(string text)
    {
        var areas = BinAreas.Kinds.Where(k => Folded(BinNames.KindOf(k)) == Folded(text)).ToList();
        return areas is [var area] ? BinAreas.CodeOf(area) : CodeNormalizer.UpperTrimmed(text);
    }

    /// <summary>Small letters with one kind of i, so that ı, İ and I read as the i they were typed for.</summary>
    private static string Folded(string text) => text.Replace('ı', 'i').Replace('İ', 'i').ToLowerInvariant();
}
