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
    internal sealed record Piece(int Page, double X, double Y, double Size, bool Bold, string Text);

    internal sealed record Border(int Page, double X, double Bottom, double Top);

    private static readonly Encoding Western = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    public static PdfDocument Open(byte[] file) => PdfReader.Open(new MemoryStream(file), PdfDocumentOpenMode.Import);

    public static List<string> Pages(byte[] file) => [.. Open(file).Pages.Cast<PdfPage>().Select(Read)];

    public static string All(byte[] file) => string.Join(' ', Pages(file));

    public static int Pictures(byte[] file) =>
        Open(file).Pages.Cast<PdfPage>().Sum(p => p.Resources.Elements.GetDictionary("/XObject")?.Elements.Count ?? 0);

    /// <summary>The pixels of the pictures of the first page.</summary>
    public static List<(int Width, int Height)> PictureSizes(byte[] file) =>
        [.. Open(file).Pages[0].Resources.Elements.GetDictionary("/XObject")!.Elements.Values.Select(item => (PdfDictionary)((PdfReference)item!).Value)
            .Select(picture => (picture.Elements.GetInteger("/Width"), picture.Elements.GetInteger("/Height")))];

    /// <summary>What is drawn at one go, with the place of its first letter in points from the lower left corner. Not for a draft: its large mark is turned.</summary>
    public static List<Piece> Pieces(byte[] file) => [.. Open(file).Pages.Cast<PdfPage>().SelectMany(PiecesOf)];

    /// <summary>The upright lines of the tables.</summary>
    public static List<Border> Borders(byte[] file)
    {
        var borders = new List<Border>();
        foreach (var (page, number) in Open(file).Pages.Cast<PdfPage>().Select((page, number) => (page, number)))
        {
            (double X, double Y) from = default;
            foreach (var step in ContentReader.ReadContent(page).OfType<COperator>())
            {
                if (step.OpCode.OpCodeName == OpCodeName.m)
                {
                    from = (Number(step, 0), Number(step, 1));
                }
                else if (step.OpCode.OpCodeName == OpCodeName.l && Math.Abs(from.X - Number(step, 0)) < 0.01)
                {
                    borders.Add(new(number, from.X, Math.Min(from.Y, Number(step, 1)), Math.Max(from.Y, Number(step, 1))));
                }
            }
        }

        return borders;
    }

    private static double Number(COperator step, int at) => step.Operands[at] is CInteger whole ? whole.Value : ((CReal)step.Operands[at]).Value;

    // A piece ends behind a hyphen too, where a line may break.
    private static string Read(PdfPage page) => string.Concat(PiecesOf(page, 0).Select(piece => piece.Text + " ")).Replace("- ", "-");

    private static List<Piece> PiecesOf(PdfPage page, int number)
    {
        var fonts = page.Resources.Elements.GetDictionary("/Font")!;
        var letters = fonts.Elements.Keys.ToDictionary(name => name, name => Letters(fonts.Elements.GetDictionary(name)!));
        var bold = fonts.Elements.Keys.Where(name => fonts.Elements.GetDictionary(name)!.Elements.GetName("/BaseFont").Contains("Bold", StringComparison.Ordinal)).ToHashSet();
        var (pieces, current, isBold, size, x, y) = (new List<Piece>(), (Dictionary<int, string>?)null, false, 0d, 0d, 0d);
        foreach (var step in ContentReader.ReadContent(page).OfType<COperator>())
        {
            if (step.OpCode.OpCodeName == OpCodeName.BT)
            {
                (x, y) = (0, 0);
            }
            else if (step.OpCode.OpCodeName == OpCodeName.Td)
            {
                (x, y) = (x + Number(step, 0), y + Number(step, 1));
            }
            else if (step.OpCode.OpCodeName == OpCodeName.Tf)
            {
                var name = ((CName)step.Operands[0]).Name;
                (current, isBold, size) = (letters[name], bold.Contains(name), Number(step, 1));
            }
            else if (step.OpCode.OpCodeName == OpCodeName.Tj)
            {
                var glyphs = ((CString)step.Operands[0]).Value;
                if (current is null)
                {
                    // A font of which only Western letters are used is written one byte a letter.
                    pieces.Add(new(number, x, y, size, isBold, Western.GetString([.. glyphs.Select(c => (byte)c)])));
                    continue;
                }

                var text = new StringBuilder();
                for (var i = 0; i + 1 < glyphs.Length; i += 2)
                {
                    text.Append(current.GetValueOrDefault((glyphs[i] << 8) | glyphs[i + 1], "?"));
                }

                pieces.Add(new(number, x, y, size, isBold, text.ToString()));
            }
        }

        return pieces;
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
