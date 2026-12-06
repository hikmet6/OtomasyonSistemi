using System.Globalization;
using System.Text;
using QRCoder;

namespace Otomasyon.Infrastructure.Qr;

/// <summary>
/// Draws a QR code as a small, scalable SVG: black modules on a white square (white also under a dark theme), the
/// four-module quiet zone included, sized only by its <c>viewBox</c> so the page decides the millimetres. Error
/// correction level M. Only QRCoder's encoder is used and the SVG is written here, so nothing can reach the
/// System.Drawing renderers, which do not work on the Ubuntu server. The same text always gives the same SVG.
/// </summary>
public static class QrSvg
{
    public static string Render(string payload)
    {
        using var data = Encode(payload);
        var matrix = data.ModuleMatrix;
        var size = matrix.Count;
        var svg = new StringBuilder(4096);
        svg.Append(CultureInfo.InvariantCulture,
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {size} {size}\" shape-rendering=\"crispEdges\">");
        svg.Append(CultureInfo.InvariantCulture, $"<rect width=\"{size}\" height=\"{size}\" fill=\"#FFFFFF\"/>");
        svg.Append("<path fill=\"#000000\" d=\"");
        for (var y = 0; y < size; y++)
        {
            var row = matrix[y];
            var x = 0;
            while (x < size)
            {
                if (!row[x])
                {
                    x++;
                    continue;
                }

                // One rectangle per run of dark modules keeps the path short.
                var start = x;
                while (x < size && row[x])
                {
                    x++;
                }

                svg.Append(CultureInfo.InvariantCulture, $"M{start} {y}h{x - start}v1h-{x - start}z");
            }
        }

        svg.Append("\"/></svg>");
        return svg.ToString();
    }

    /// <summary>The QR version (1 = 21×21 modules) the text needs; a bin label should stay at 1–2.</summary>
    public static int Version(string payload)
    {
        using var data = Encode(payload);
        return data.Version;
    }

    private static QRCodeData Encode(string payload)
    {
        ArgumentException.ThrowIfNullOrEmpty(payload);
        using var generator = new QRCodeGenerator();
        return generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
    }
}
