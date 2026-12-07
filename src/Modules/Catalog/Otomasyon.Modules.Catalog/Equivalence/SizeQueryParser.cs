using System.Globalization;
using System.Text.RegularExpressions;
using Otomasyon.Modules.Catalog.Belts;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>
/// A size typed in the search box. <see cref="Bore"/>, <see cref="Outer"/> and <see cref="Width"/> are the numbers read
/// as a bearing's d × D [× B]; <see cref="Belt"/> is set when two numbers also fit the belt rule of issue 06 (top width
/// × a length of at least 250 mm).
/// </summary>
internal sealed record SizeQuery(decimal Bore, decimal Outer, decimal? Width, BeltSizeQuery? Belt);

/// <summary>
/// Reads <c>20x42x12</c>, <c>20X42</c>, <c>20*42*12</c>, <c>20×42×12</c> and <c>17 x 1350</c>: two or three numbers
/// joined by <c>x X * ×</c>, blanks free, a comma or a dot as the decimal mark. Numbers separated by blanks alone are
/// not a size (<c>6204 2</c> is a code being typed). Pure.
/// </summary>
internal static partial class SizeQueryParser
{
    [GeneratedRegex(
        @"^\s*(\d{1,5}(?:[.,]\d{1,2})?)\s*[xX*×]\s*(\d{1,5}(?:[.,]\d{1,2})?)(?:\s*[xX*×]\s*(\d{1,5}(?:[.,]\d{1,2})?))?\s*$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    public static SizeQuery? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || Pattern().Match(text) is not { Success: true } match)
        {
            return null;
        }

        var bore = Number(match.Groups[1].Value);
        var outer = Number(match.Groups[2].Value);
        decimal? width = match.Groups[3].Success ? Number(match.Groups[3].Value) : null;
        if (bore <= 0 || outer <= 0 || width <= 0)
        {
            return null;
        }

        var belt = width is null ? BeltCodeParser.Parse(text, []) as BeltSizeQuery : null;
        return new SizeQuery(bore, outer, width, belt);
    }

    /// <summary>A size as it is compared: rounded to a hundredth of a millimetre.</summary>
    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static decimal Number(string text) =>
        Round(decimal.Parse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture));
}
