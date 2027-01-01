using System.IO;
using Otomasyon.Desktop.Start;

namespace Otomasyon.Desktop.Files;

/// <summary>What is said about files that are saved and shown.</summary>
internal static class FileTexts
{
    public const string Excel = "Excel dosyası";

    public const string Pdf = "PDF dosyası";

    public const string AnyFile = "Bütün dosyalar";

    public const string Print = "Yazdır";

    public const string Save = "Kaydet";

    public const string OpenFolder = "Klasörü aç";

    public const string ReplaceQuestion = "Dosyanın üzerine yazılsın mı?";

    public const string IsReplaced = "Seçtiğiniz klasörde bu adda bir dosya var. Üzerine yazarsanız eskisi kaybolur.";

    public const string Replace = "Üzerine yaz";

    private const string InUse = "Dosya başka bir programda açık. Orada kapatıp yeniden deneyin.";

    private const string NoRight = "Windows bu dosyayı o klasöre yazmaya izin vermiyor. Başka bir klasör seçin.";

    private const string DiskFull = "Diskte yer kalmadı. Yer açın ya da başka bir yer seçin.";

    private const string NotThere = "Seçtiğiniz yere ulaşılamıyor. Bağlı olduğunu kontrol edin ya da başka bir yer seçin.";

    public static string Saved(string fileName) => $"Kaydedildi: {fileName}";

    public static string OpenedBehind(string fileName) => $"PDF arkadaki bir sekmede açıldı: {fileName}";

    public static string NoPdf(string fileName) => $"Açılamadı: {fileName}. Sunucudan gelen dosya PDF değil; yeniden deneyin.";

    /// <param name="left">The name of a file that could not be taken away again.</param>
    public static string NotSaved(string fileName, Exception exception, string? left = null) =>
        $"Kaydedilemedi: {fileName}. {Why(exception)}" + (left is null ? "" : $" Klasörde “{left}” adında fazladan bir dosya kaldı; Windows silmeye izin vermedi.");

    /// <summary>Read by the person when they come back.</summary>
    public static string NotAskedFor(string fileName) => $"Kaydedilmedi: {fileName}. Yer seçilmeden çalışma alanı kilitlendi; dosyayı yeniden indirin.";

    private static string Why(Exception exception) => (exception.HResult & 0xFFFF) switch
    {
        32 or 33 => InUse, // Somebody else has it open, or a part of it.
        _ => DataFolder.ProblemOf(exception) switch
        {
            DataFolderProblem.NoRight => NoRight,
            DataFolderProblem.DiskFull => DiskFull,
            _ => NotThere,
        },
    };
}
