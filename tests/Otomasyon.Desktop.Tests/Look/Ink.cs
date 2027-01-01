using System.Windows.Media;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>Something written or drawn, and the colour behind it.</summary>
internal sealed record Ink(string Where, Color Colour, Color Ground, bool IsText)
{
    /// <summary>As the accessibility rules of the web (WCAG 2) count it: 1 is the same colour, 21 is black on white.</summary>
    public double Contrast
    {
        get
        {
            var (one, other) = (Luminance(Colour), Luminance(Ground));
            return (Math.Max(one, other) + 0.05) / (Math.Min(one, other) + 0.05);
        }
    }

    private static double Luminance(Color colour) => (0.2126 * Linear(colour.R)) + (0.7152 * Linear(colour.G)) + (0.0722 * Linear(colour.B));

    private static double Linear(byte part)
    {
        var share = part / 255.0;
        return share <= 0.04045 ? share / 12.92 : Math.Pow((share + 0.055) / 1.055, 2.4);
    }
}
