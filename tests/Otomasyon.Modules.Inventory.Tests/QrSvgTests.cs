using System.Text.RegularExpressions;
using Otomasyon.Infrastructure.Qr;

namespace Otomasyon.Modules.Inventory.Tests;

public sealed partial class QrSvgTests
{
    [Fact]
    public void The_same_text_gives_the_same_svg() =>
        Assert.Equal(QrSvg.Render("B:MAGAZA:AB01"), QrSvg.Render("B:MAGAZA:AB01"));

    [Fact]
    public void Different_texts_give_different_codes() =>
        Assert.NotEqual(QrSvg.Render("B:MAGAZA:AB01"), QrSvg.Render("B:MAGAZA:AB02"));

    [Fact]
    public void Is_a_scalable_svg_with_a_view_box_and_no_fixed_size()
    {
        var svg = QrSvg.Render("B:MAGAZA:AB01");

        Assert.StartsWith("<svg", svg, StringComparison.Ordinal);
        Assert.Matches(ViewBox(), svg);
        Assert.DoesNotMatch(FixedSize(), svg);
    }

    [Fact]
    public void A_bin_label_fits_a_small_code_with_its_quiet_zone()
    {
        // Version 1 is 21 modules, version 2 is 25; four modules of quiet zone on each side.
        var size = int.Parse(ViewBox().Match(QrSvg.Render("B:MAGAZA:AB01")).Groups["size"].Value, System.Globalization.CultureInfo.InvariantCulture);

        Assert.True(size <= 25 + 8, $"The code is {size} modules wide.");
        Assert.InRange(QrSvg.Version("B:MAGAZA:AB01"), 1, 2);
        Assert.True(QrSvg.Version("B:DEPO-1:PALET-10") <= 2);
    }

    [Theory]
    [InlineData("B:MAGAZA:AB01")]
    [InlineData("B:DEPO-1:PALET-10")]
    [InlineData("B:MAGAZA:GIDECEKLER")]
    public void Four_white_modules_surround_the_code_on_every_side(string payload)
    {
        var svg = QrSvg.Render(payload);
        var size = int.Parse(ViewBox().Match(svg).Groups["size"].Value, System.Globalization.CultureInfo.InvariantCulture);
        var runs = Run().Matches(svg).Select(m => (X: Number(m, "x"), Y: Number(m, "y"), Length: Number(m, "n"))).ToList();

        // Version v is 17 + 4v modules; the quiet zone adds four on each side.
        Assert.Equal(17 + (4 * QrSvg.Version(payload)) + 8, size);
        Assert.NotEmpty(runs);
        Assert.All(runs, r =>
        {
            Assert.InRange(r.Y, 4, size - 5);
            Assert.InRange(r.X, 4, size - 4 - r.Length);
        });

        // The top-left finder pattern starts right after the quiet zone: seven dark modules at (4, 4).
        Assert.Contains((4, 4, 7), runs);
    }

    [Fact]
    public void Draws_black_on_white_and_loads_nothing_from_outside()
    {
        var svg = QrSvg.Render("B:MAGAZA:AB01");

        Assert.Contains("#000000", svg, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("#FFFFFF", svg, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("href", svg, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("url(", svg, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<script", svg, StringComparison.OrdinalIgnoreCase);
    }

    private static int Number(Match match, string group) =>
        int.Parse(match.Groups[group].Value, System.Globalization.CultureInfo.InvariantCulture);

    [GeneratedRegex(@"M(?<x>\d+) (?<y>\d+)h(?<n>\d+)v1h-\d+z")]
    private static partial Regex Run();

    [GeneratedRegex(@"viewBox=""0 0 (?<size>\d+) \k<size>""")]
    private static partial Regex ViewBox();

    [GeneratedRegex(@"<svg[^>]*\s(width|height)=""\d")]
    private static partial Regex FixedSize();
}
