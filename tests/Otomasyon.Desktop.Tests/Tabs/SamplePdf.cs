using System.Globalization;
using System.Text;

namespace Otomasyon.Desktop.Tests.Tabs;

/// <summary>A small PDF made here: A4 sheets, each filled with one colour, so that a picture tells whether it is shown, and with links that fill a quarter each.</summary>
internal static class SamplePdf
{
    /// <summary>The first sheet; the others are green. The browser paints nothing else like it.</summary>
    public static readonly System.Windows.Media.Color First = System.Windows.Media.Color.FromRgb(255, 0, 255);

    /// <param name="ballast">Bytes nobody sees, to make it as large as one with pictures.</param>
    /// <param name="upper">Where the first quarter of the first sheet leads, from the top.</param>
    /// <param name="lower">Where the second quarter leads. A view as wide as the sheet shows no more than these two.</param>
    public static byte[] Make(int sheets = 1, int ballast = 0, string? upper = null, string? lower = null)
    {
        List<byte[]> parts =
        [
            Text("<< /Type /Catalog /Pages 2 0 R >>"),
            Text($"<< /Type /Pages /Count {sheets} /Kids [{string.Join(' ', Enumerable.Range(0, sheets).Select(at => $"{4 + (at * 2)} 0 R"))}] >>"),
            Stream(new byte[ballast]),
        ];
        for (var at = 0; at < sheets; at++)
        {
            var links = at > 0 ? "" : Link(631, 842, upper) + Link(421, 631, lower);
            parts.Add(Text($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << >> /Contents {5 + (at * 2)} 0 R /Annots [{links}] >>"));
            parts.Add(Stream(Encoding.ASCII.GetBytes((at == 0 ? "1 0 1" : "0 1 0") + " rg 0 0 595 842 re f")));
        }

        using var file = new MemoryStream();
        Write("%PDF-1.7\n");
        List<long> places = [];
        foreach (var part in parts)
        {
            places.Add(file.Position);
            Write($"{places.Count} 0 obj\n");
            file.Write(part);
            Write("\nendobj\n");
        }

        var table = file.Position;
        Write($"xref\n0 {parts.Count + 1}\n0000000000 65535 f \n");
        places.ForEach(place => Write(place.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n"));
        Write($"trailer\n<< /Size {parts.Count + 1} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF\n");
        return file.ToArray();

        void Write(string text) => file.Write(Encoding.ASCII.GetBytes(text));
    }

    private static string Link(int from, int to, string? address) => address is null
        ? ""
        : $"<< /Type /Annot /Subtype /Link /Rect [0 {from} 595 {to}] /Border [0 0 0] /A << /S /URI /URI ({address}) >> >> ";

    private static byte[] Text(string text) => Encoding.ASCII.GetBytes(text);

    private static byte[] Stream(byte[] content) => [.. Text($"<< /Length {content.Length} >>\nstream\n"), .. content, .. Text("\nendstream")];
}
