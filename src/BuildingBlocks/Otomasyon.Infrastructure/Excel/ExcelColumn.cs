namespace Otomasyon.Infrastructure.Excel;

/// <summary>How a column is written to a sheet: code columns are text, so a leading zero or <c>6004 ZZ</c> never turns into a number.</summary>
public enum ExcelColumnKind
{
    Text = 0,
    Code = 1,
    Number = 2,
    Integer = 3,
    Date = 4,
    Boolean = 5,
}

/// <summary>
/// One column of a template, an export or a read. <see cref="Header"/> is the Turkish header the file carries; reading
/// matches it folded (<see cref="SharedKernel.SearchText.Fold(string?)"/>: case, Turkish letters and blanks do not matter).
/// </summary>
public sealed record ExcelColumn(
    string Header,
    ExcelColumnKind Kind = ExcelColumnKind.Text,
    bool Required = false,
    string Description = "",
    string Example = "",
    bool IsKey = false,
    double Width = 0)
{
    /// <summary>
    /// Other headers a read also takes for this column, matched folded like <see cref="Header"/> (issue 14: the owner's
    /// stock file says <c>Stok</c> for <c>Miktar</c>). A row still answers to <see cref="Header"/>; templates and exports
    /// write only <see cref="Header"/>. A file carrying two headers of one column is refused.
    /// </summary>
    public IReadOnlyList<string> Aliases { get; init; } = [];
}

/// <summary>The fixed limits of Excel files (issue 13 defaults; code constants).</summary>
public static class ExcelLimits
{
    /// <summary>Largest upload, in bytes (40 MB).</summary>
    public const long MaxFileBytes = Otomasyon.SharedKernel.Excel.ImportTexts.MaxFileBytes;

    /// <summary>Most data rows a read or an export takes.</summary>
    public const int MaxRows = 100_000;

    /// <summary>Longest cell text a read takes.</summary>
    public const int MaxCellLength = 1_000;

    /// <summary>Most bytes the parts of an uploaded file may unpack to (a zip bomb guard).</summary>
    public const long MaxUnpackedBytes = 256L * 1024 * 1024;

    /// <summary>
    /// Most bytes the shared-string part may unpack to: every text of the file lives there and ClosedXML holds it as .NET
    /// strings (twice the bytes). A 50,000-card file needs a few MB.
    /// </summary>
    public const long MaxSharedStringBytes = 64L * 1024 * 1024;

    /// <summary>
    /// Most cells (<c>&lt;c&gt;</c> elements, blank formatted ones included) the worksheets may hold together: ClosedXML
    /// keeps about 220 bytes per cell (Step 0), so this caps a read near 450 MB. 100,000 rows × 20 columns; the 50,000-card
    /// file has 700,000.
    /// </summary>
    public const int MaxCells = 2_000_000;

    /// <summary>The name of the column guide sheet every template and export carries second.</summary>
    public const string GuideSheet = "Açıklama";
}
