using System.Globalization;
using System.Text.Json.Serialization;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>How labels are printed: an A4 sheet or a roll printer.</summary>
public enum LabelPrintMode
{
    Sheet = 1,
    Roll = 2,
}

/// <summary>
/// The label page's settings, kept (<see cref="Preferences.IPreferenceStore"/>) so the next print starts from the last sheet. The
/// custom sheet's numbers are the ones on the label pack.
/// </summary>
public sealed class LabelPrintSettings
{
    public const string StorageKey = "otomasyon.etiket.ayar";

    /// <summary>The key of the custom sheet (numbers typed by hand).</summary>
    public const string CustomKey = "ozel";

    public LabelPrintMode Mode { get; set; } = LabelPrintMode.Sheet;

    public string SheetKey { get; set; } = LabelSheets.DefaultKey;

    public int CustomColumns { get; set; } = 3;

    public int CustomRows { get; set; } = 7;

    public double CustomWidthMm { get; set; } = 63.5;

    public double CustomHeightMm { get; set; } = 38.1;

    public double CustomLeftMm { get; set; } = 7.2;

    public double CustomTopMm { get; set; } = 15.1;

    public double CustomColumnGapMm { get; set; } = 2.5;

    public double CustomRowGapMm { get; set; }

    public double RollWidthMm { get; set; } = 50;

    public double RollHeightMm { get; set; } = 30;

    /// <summary>The first label cell to use on a partly used sheet (from 1); the cells before it stay empty.</summary>
    public int StartAt { get; set; } = 1;

    /// <summary>How many labels each bin gets.</summary>
    public int Copies { get; set; } = 1;

    /// <summary>Draws each label's outline: a test print on plain paper, held against the label sheet, shows the alignment.</summary>
    public bool DrawFrame { get; set; }

    /// <summary>Writes "MAGAZA · AB01" above the large code (the owner's choice: the location code, not its name).</summary>
    public bool ShowBranch { get; set; } = true;

    /// <summary>The sheet in use: the chosen ready sheet or the custom numbers.</summary>
    [JsonIgnore]
    public LabelSheetSpec Sheet => SheetKey != CustomKey
        ? LabelSheets.FindOrDefault(SheetKey).Spec
        : new LabelSheetSpec(CustomColumns, CustomRows, CustomWidthMm, CustomHeightMm, CustomLeftMm, CustomTopMm, CustomColumnGapMm, CustomRowGapMm);

    [JsonIgnore]
    public double LabelWidthMm => Mode == LabelPrintMode.Roll ? RollWidthMm : Sheet.LabelWidthMm;

    [JsonIgnore]
    public double LabelHeightMm => Mode == LabelPrintMode.Roll ? RollHeightMm : Sheet.LabelHeightMm;

    /// <summary>
    /// Settings saved by an older version may name a sheet that is no longer offered: that sheet is replaced by the
    /// default (never silently by the custom numbers) and the returned note says so; null when nothing changed.
    /// </summary>
    public string? ReplaceUnknownSheet()
    {
        if (SheetKey == CustomKey || LabelSheets.Find(SheetKey) is not null)
        {
            return null;
        }

        var fallback = LabelSheets.FindOrDefault(null);
        SheetKey = fallback.Key;
        StartAt = 1;
        return $"Kayıtlı etiket kâğıdı artık listede yok; {fallback.Name} seçildi. Yazdırmadan önce kâğıdı kontrol edin.";
    }

    /// <summary>The sizes that are missing here, taken from <paramref name="kept"/>.</summary>
    public void FillSizes(LabelPrintSettings kept)
    {
        static double Or(double size, double kept) => size == 0 ? kept : size;
        (RollWidthMm, RollHeightMm) = (Or(RollWidthMm, kept.RollWidthMm), Or(RollHeightMm, kept.RollHeightMm));
        (CustomWidthMm, CustomHeightMm) = (Or(CustomWidthMm, kept.CustomWidthMm), Or(CustomHeightMm, kept.CustomHeightMm));
        (CustomLeftMm, CustomTopMm) = (Or(CustomLeftMm, kept.CustomLeftMm), Or(CustomTopMm, kept.CustomTopMm));
        (CustomColumnGapMm, CustomRowGapMm) = (Or(CustomColumnGapMm, kept.CustomColumnGapMm), Or(CustomRowGapMm, kept.CustomRowGapMm));
    }

    /// <summary>Why the settings cannot print, in Turkish; null when they can.</summary>
    public string? Problem()
    {
        if (Copies is < 1 or > 50)
        {
            return "Kopya sayısı 1-50 arasında olmalı.";
        }

        if (Mode == LabelPrintMode.Roll)
        {
            return RollWidthMm < LabelSheetSpec.MinLabelMm || RollHeightMm < LabelSheetSpec.MinLabelMm
                || RollWidthMm > LabelSheetSpec.PageWidthMm || RollHeightMm > LabelSheetSpec.PageHeightMm
                ? $"Rulo etiket en az {LabelSheetSpec.MinLabelMm:0} mm, en çok A4 boyunda olmalı."
                : null;
        }

        if (Sheet.Validate() is { } problem)
        {
            return problem;
        }

        return StartAt < 1 || StartAt > Sheet.PerPage ? $"Başlangıç etiketi 1-{Sheet.PerPage} arasında olmalı." : null;
    }

    /// <summary>A length for CSS: invariant digits (the page runs in Turkish, where 37,1 would break the style) and mm.</summary>
    public static string Mm(double value) => value.ToString("0.###", CultureInfo.InvariantCulture) + "mm";

    public static string Pt(double value) => value.ToString("0.#", CultureInfo.InvariantCulture) + "pt";
}
