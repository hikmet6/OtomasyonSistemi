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

    [GeneratedRegex(@"viewBox=""0 0 (?<size>\d+) \k<size>""")]
    private static partial Regex ViewBox();

    [GeneratedRegex(@"<svg[^>]*\s(width|height)=""\d")]
    private static partial Regex FixedSize();
}
