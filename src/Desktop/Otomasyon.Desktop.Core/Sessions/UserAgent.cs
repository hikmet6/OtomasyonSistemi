using System.Globalization;
using System.Text;

namespace Otomasyon.Desktop.Core.Sessions;

/// <summary>
/// What the program calls itself in every request: <c>Otomasyon-Masaustu/2027.101.903 (Windows 10.0.19045; MAGAZA-PC)</c>. The administrator
/// who approves a waiting computer knows it by the name in there (ADR 0034).
/// </summary>
public static class UserAgent
{
    /// <param name="version">The version of the program, from its publish stamp (ADR 0035).</param>
    public static string OfThisComputer(string version) =>
        Of(version, Environment.OSVersion.Version.ToString(fieldCount: 3), Environment.MachineName);

    internal static string Of(string version, string windows, string computer) =>
        $"Otomasyon-Masaustu/{Plain(version)} (Windows {Plain(windows)}; {Plain(computer)})";

    /// <summary>
    /// Without what a header cannot hold or what would end the part the name stands in. A computer may be called MAĞAZA-PC: a letter loses only its
    /// mark, so the name is still readable.
    /// </summary>
    private static string Plain(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var letter in text.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark))
        {
            plain.Append(letter switch
            {
                // The one Turkish letter that is no letter with a mark to Unicode.
                'ı' => 'i',
                '(' or ')' or ';' or '\\' => '_',
                > ' ' and < '\x7f' => letter,
                _ => '_',
            });
        }

        return plain.ToString();
    }
}
