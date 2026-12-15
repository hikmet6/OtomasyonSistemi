using System.Globalization;

namespace Otomasyon.SharedKernel.Excel;

/// <summary>The Turkish texts of the "Excel İçe Aktar" screen (issue 13); pure, so they are tested without a browser.</summary>
public static class ImportTexts
{
    /// <summary>The one 40 MB upload limit: the screen, the endpoint and the reader all use it (fix round, N1).</summary>
    public const long MaxFileBytes = 40L * 1024 * 1024;

    public const string AddOnly = "Yalnız yeni kayıt ekle";

    public const string AddAndUpdate = "Var olanı da güncelle";

    public const string FileTooLarge = "Dosya 40 MB'tan büyük; dosyayı bölün.";

    public const string NotExcel = "Bir Excel (.xlsx) dosyası seçin.";

    public const string FileChanged = "Dosya değişti; yeniden deneyin.";

    public const string WriteUnanswered =
        "Sunucudan yanıt alınamadı; yazma sunucuda sürüyor ya da tamamlanmış olabilir. Neyin yazıldığını görmek için "
        + "biraz sonra \"Dene\" düğmesine yeniden basın.";

    /// <summary>Issue 14: the help under the Açılış tarihi field of the opening stock template.</summary>
    public const string OpeningDateHelp = "Giriş tarihi boş satırlara yazılır.";

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>
    /// Issue 14: the query parameter of the opening stock template, one constant for the template, the screen and the
    /// tests (review 14, platform N2).
    /// </summary>
    public const string OpeningDateParameter = "openingDate";

    /// <summary>Issue 14: the opening date as the opening stock template reads it (<c>openingDate=yyyy-MM-dd</c>).</summary>
    public static string OpeningDateQuery(DateOnly date) =>
        OpeningDateParameter + "=" + date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Issue 14: an opening date may be today or earlier (the server refuses a later one too).</summary>
    public static bool OpeningDateReady(DateOnly date, DateOnly today) => date <= today;

    /// <summary>
    /// Why "Dene" waits for the Açılış tarihi field (review 14, platform M6): none picked, or a day after today (the field
    /// takes a typed date too); null when the date is fine.
    /// </summary>
    public static string? OpeningDateError(DateOnly? date, DateOnly today) => date switch
    {
        null => "Açılış tarihi seçin.",
        { } day when !OpeningDateReady(day, today) => "Açılış tarihi bugünden sonra olamaz.",
        _ => null,
    };

    /// <summary>What a dry run was asked for: the template and its parameter (review 14, platform M1).</summary>
    public static string RequestKey(string templateKey, string? query) => $"{templateKey}?{query}";

    /// <summary>
    /// Whether "Onayla ve yaz" may be pressed: a clean dry run of this very file, asked for the template and parameter on
    /// the screen now (<see cref="RequestKey"/>): a date or template changed while "Dene" ran must not write a dry run
    /// the user did not see (review 14, platform M1).
    /// </summary>
    public static bool CanWrite(ImportReport? dryRun, string? currentHash, string? triedRequest, string currentRequest) =>
        CanWrite(dryRun, currentHash) && triedRequest is not null && string.Equals(triedRequest, currentRequest, StringComparison.Ordinal);

    /// <summary>A column in the hub's list: "Miktar * (ya da Stok)"; the star marks a required column (review 14, platform M2).</summary>
    public static string ColumnLabel(ImportColumnInfo column)
    {
        ArgumentNullException.ThrowIfNull(column);
        var label = column.Required ? column.Header + " *" : column.Header;
        return column.Aliases is { Count: > 0 } aliases ? $"{label} (ya da {string.Join(", ", aliases)})" : label;
    }

    /// <summary>A count with Turkish thousands separators: 2318 → "2.318".</summary>
    public static string Count(int value) => value.ToString("N0", Turkish);

    /// <summary>The summary chips: "Yeni 3", "Güncellenecek 1", "Aynı 5", "Hatalı 2" (after a write "Güncellendi").</summary>
    public static IReadOnlyList<(string Label, int Count)> Chips(ImportReport report) =>
    [
        (report.Committed ? "Yazıldı" : "Yeni", report.Created),
        (report.Committed ? "Güncellendi" : "Güncellenecek", report.Updated),
        ("Aynı", report.Unchanged),
        ("Hatalı", report.Invalid),
    ];

    /// <summary>The line under a cut error table: "… ve 340 hata daha (hata raporunda hepsi var)."; null when all are shown.</summary>
    public static string? MoreIssues(ImportReport report) =>
        report.TotalIssues > report.Issues.Count
            ? $"… ve {Count(report.TotalIssues - report.Issues.Count)} hata daha (hata raporunda hepsi var)."
            : null;

    /// <summary>Whether "Onayla ve yaz" may be pressed: a clean dry run of this very file.</summary>
    public static bool CanWrite(ImportReport? dryRun, string? currentHash) =>
        dryRun is { Committed: false, Invalid: 0, Stopped: null } && dryRun.Created + dryRun.Updated > 0 && dryRun.FileHash == currentHash;

    /// <summary>
    /// What the screen does after a write that failed: whether the dry-run report stays (and with it "Onayla ve yaz"), and
    /// the message. A write that got no answer may have been written, or be still writing; pressing "Onayla ve yaz" on the
    /// old report could open the new cards of a file without a natural key (Cariler) twice, so the report goes and the user
    /// runs "Dene" again to see what was written (review 13 fix round, NF-2). A changed file also drops the report.
    /// </summary>
    public static (bool KeepDryRun, string Message) FailedWrite(string errorText, bool noAnswer, bool fileChanged) =>
        fileChanged ? (false, FileChanged)
        : noAnswer ? (false, WriteUnanswered)
        : (true, errorText);

    /// <summary>The result line of a write: "2.318 kayıt yazıldı (2.000 yeni, 318 güncellendi)." or why it stopped.</summary>
    public static string Result(ImportReport report)
    {
        if (report.Stopped is { } stopped)
        {
            return report.Written > 0 ? $"{Count(report.Written)} kayıt yazıldıktan sonra durdu: {stopped}" : $"Yazılmadı: {stopped}";
        }

        if (!report.Committed)
        {
            return report.Invalid > 0 ? $"Yazılmadı: {Count(report.Invalid)} hatalı satır var." : "Yazılmadı.";
        }

        var written = report.Created + report.Updated;
        return written == 0
            ? "Yazılacak değişiklik yoktu."
            : $"{Count(written)} kayıt yazıldı ({Count(report.Created)} yeni, {Count(report.Updated)} güncellendi).";
    }

    /// <summary>Checks the chosen file before it is read into the browser's memory: the refusal, or null.</summary>
    public static string? CheckFile(string name, long size) =>
        !name.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) ? NotExcel
        : size > MaxFileBytes ? FileTooLarge
        : size == 0 ? NotExcel
        : null;
}
