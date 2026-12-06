namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>
/// The geometry of an A4 sheet of sticky labels, in millimetres: the grid, the label size, the margins to the first
/// label and the gaps between labels. The numbers come from the label pack (the owner types them; the system never
/// guesses a sheet).
/// </summary>
public sealed record LabelSheetSpec(
    int Columns,
    int Rows,
    double LabelWidthMm,
    double LabelHeightMm,
    double LeftMarginMm = 0,
    double TopMarginMm = 0,
    double ColumnGapMm = 0,
    double RowGapMm = 0)
{
    public const double PageWidthMm = 210;
    public const double PageHeightMm = 297;
    public const double MinLabelMm = 15;

    /// <summary>Rounding slack, so a sheet that fills the page exactly (3 × 70 = 210) is not refused.</summary>
    private const double Tolerance = 0.01;

    public int PerPage => Columns * Rows;

    /// <summary>The left edge of a column (from 0), from the page's left edge.</summary>
    public double LeftOf(int column) => LeftMarginMm + (column * (LabelWidthMm + ColumnGapMm));

    /// <summary>The top edge of a row (from 0), from the page's top edge.</summary>
    public double TopOf(int row) => TopMarginMm + (row * (LabelHeightMm + RowGapMm));

    /// <summary>Why the sheet cannot be printed on A4, in Turkish; null when it can.</summary>
    public string? Validate()
    {
        if (Columns < 1)
        {
            return "Sütun sayısı en az 1 olmalı.";
        }

        if (Rows < 1)
        {
            return "Satır sayısı en az 1 olmalı.";
        }

        if (LeftMarginMm < 0 || TopMarginMm < 0 || ColumnGapMm < 0 || RowGapMm < 0)
        {
            return "Kenar boşlukları ve aralıklar negatif olamaz.";
        }

        if (LabelWidthMm < MinLabelMm || LabelHeightMm < MinLabelMm)
        {
            return $"Etiket en az {MinLabelMm:0} mm × {MinLabelMm:0} mm olmalı; daha küçüğünde QR okunmaz.";
        }

        if (LeftOf(Columns - 1) + LabelWidthMm > PageWidthMm + Tolerance)
        {
            return $"Etiketler A4 genişliğine ({PageWidthMm:0} mm) sığmıyor; sol boşluk, etiket genişliği ve sütun aralığını kontrol edin.";
        }

        return TopOf(Rows - 1) + LabelHeightMm > PageHeightMm + Tolerance
            ? $"Etiketler A4 yüksekliğine ({PageHeightMm:0} mm) sığmıyor; üst boşluk, etiket yüksekliği ve satır aralığını kontrol edin."
            : null;
    }
}

/// <summary>A ready-made sheet the screen offers by name.</summary>
public sealed record LabelSheetPreset(string Key, string Name, LabelSheetSpec Spec);

/// <summary>Common A4 label sheets sold in Turkey; "Özel" (custom) is typed by hand on the screen.</summary>
public static class LabelSheets
{
    /// <summary>The 24-label sheet: the most common one, and the default until the owner picks his pack.</summary>
    public const string DefaultKey = "24";

    public static readonly IReadOnlyList<LabelSheetPreset> All =
    [
        new("24", "24'lü (3×8, 70 × 37,1 mm, kenarsız)", new(3, 8, 70, 37.125)),
        new("21", "21'li (3×7, 63,5 × 38,1 mm; Avery L7160 ölçüsü)", new(3, 7, 63.5, 38.1, 7.2, 15.1, 2.5)),
        new("16", "16'lı (2×8, 105 × 37,1 mm, kenarsız)", new(2, 8, 105, 37.125)),
        new("14", "14'lü (2×7, 99,1 × 38,1 mm; Avery L7163 ölçüsü)", new(2, 7, 99.1, 38.1, 4.65, 15.1, 2.5)),
        new("12", "12'li (2×6, 105 × 49,5 mm, kenarsız)", new(2, 6, 105, 49.5)),
        new("8", "8'li (2×4, 105 × 74,25 mm, kenarsız)", new(2, 4, 105, 74.25)),
    ];

    public static LabelSheetPreset? Find(string? key) => All.FirstOrDefault(p => p.Key == key);

    /// <summary>The sheet saved in a browser, or the default when that sheet is no longer offered.</summary>
    public static LabelSheetPreset FindOrDefault(string? key) => Find(key) ?? Find(DefaultKey)!;
}

/// <summary>
/// How the content sits on one label: the QR code on the left, as tall as the label allows; on the right the location
/// caption (small) and the bin code (large and bold), both shrunk to fit their width.
/// </summary>
public static class LabelLayout
{
    /// <summary>Inner padding on every side of a label.</summary>
    public const double PaddingMm = 1.5;

    /// <summary>The QR code never takes more of the width than this, so the code text keeps room.</summary>
    public const double MaxQrWidthShare = 0.55;

    public const double MaxCodeFontPt = 28;
    public const double MinCodeFontPt = 10;
    public const double MaxCaptionFontPt = 9;
    public const double MinCaptionFontPt = 6;

    /// <summary>
    /// Average advance of a bold capital or digit, in em. Arial Bold capitals run 0.61-0.78 em (W 0.94), digits 0.56; 0.75
    /// keeps a word of wide capitals such as GİDECEKLER inside the label.
    /// </summary>
    public const double CharacterWidthEm = 0.75;

    public const double MmPerPoint = 25.4 / 72;

    /// <summary>The side of the square QR code on a label of this size.</summary>
    public static double QrSizeMm(double labelWidthMm, double labelHeightMm) =>
        Math.Max(0, Math.Min(labelHeightMm - (2 * PaddingMm), labelWidthMm * MaxQrWidthShare));

    /// <summary>The width left for the text beside the QR code.</summary>
    public static double TextWidthMm(double labelWidthMm, double labelHeightMm) =>
        Math.Max(0, labelWidthMm - QrSizeMm(labelWidthMm, labelHeightMm) - (3 * PaddingMm));

    /// <summary>The bin code's font size: large for a short code, smaller as it gets longer, never below the floor.</summary>
    public static double CodeFontPt(int codeLength, double textWidthMm) =>
        Fit(codeLength, textWidthMm, MinCodeFontPt, MaxCodeFontPt);

    /// <summary>The location caption's font size (e.g. "MAGAZA · AB01").</summary>
    public static double CaptionFontPt(int textLength, double textWidthMm) =>
        Fit(textLength, textWidthMm, MinCaptionFontPt, MaxCaptionFontPt);

    private static double Fit(int length, double widthMm, double min, double max)
    {
        var fitting = widthMm / (Math.Max(length, 1) * CharacterWidthEm * MmPerPoint);
        return Math.Round(Math.Clamp(fitting, min, max), 1, MidpointRounding.ToZero);
    }
}
