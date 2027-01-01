using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;
using PdfSharp.Pdf.IO;

namespace Otomasyon.Modules.Crm.Tests;

/// <summary>
/// What a reader of a PDF can copy out of it, page by page: the letters come from the table the file itself carries, so a letter that
/// the font lacks or the library loses does not appear. Pieces are parted by spaces, since each word is drawn by itself.
/// </summary>
internal static partial class PdfText
{
    private static readonly Encoding Western = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    public static PdfDocument Open(byte[] file) => PdfReader.Open(new MemoryStream(file), PdfDocumentOpenMode.Import);

    public static List<string> Pages(byte[] file) => [.. Open(file).Pages.Cast<PdfPage>().Select(Read)];

    public static string All(byte[] file) => string.Join(' ', Pages(file));

    public static int Pictures(byte[] file) =>
        Open(file).Pages.Cast<PdfPage>().Sum(p => p.Resources.Elements.GetDictionary("/XObject")?.Elements.Count ?? 0);

    private static string Read(PdfPage page)
    {
        var fonts = page.Resources.Elements.GetDictionary("/Font")!;
        var letters = fonts.Elements.Keys.ToDictionary(name => name, name => Letters(fonts.Elements.GetDictionary(name)!));
        var (text, current) = (new StringBuilder(), (Dictionary<int, string>?)null);
        foreach (var step in ContentReader.ReadContent(page).OfType<COperator>())
        {
            if (step.OpCode.OpCodeName == OpCodeName.Tf)
            {
                current = letters[((CName)step.Operands[0]).Name];
            }
            else if (step.OpCode.OpCodeName == OpCodeName.Tj)
            {
                var glyphs = ((CString)step.Operands[0]).Value;
                if (current is null)
                {
                    // A font of which only Western letters are used is written one byte a letter.
                    text.Append(Western.GetString([.. glyphs.Select(c => (byte)c)])).Append(' ');
                    continue;
                }

                for (var i = 0; i + 1 < glyphs.Length; i += 2)
                {
                    text.Append(current.GetValueOrDefault((glyphs[i] << 8) | glyphs[i + 1], "?"));
                }

                text.Append(' ');
            }
        }

        // A piece ends behind a hyphen too, where a line may break.
        return text.Replace("- ", "-").ToString();
    }

    /// <summary>The letters by their two bytes; null for a font that has no table.</summary>
    private static Dictionary<int, string>? Letters(PdfDictionary font)
    {
        if (font.Elements["/ToUnicode"] is not PdfReference reference)
        {
            return null;
        }

        var table = Encoding.ASCII.GetString(((PdfDictionary)reference.Value).Stream.UnfilteredValue);
        return Ranges().Matches(table).ToDictionary(m => Hex(m.Groups[1].Value), m => ((char)Hex(m.Groups[2].Value)).ToString());
    }

    private static int Hex(string digits) => int.Parse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    [GeneratedRegex("<([0-9A-Fa-f]{4})><[0-9A-Fa-f]{4}><([0-9A-Fa-f]{4})>")]
    private static partial Regex Ranges();
}
