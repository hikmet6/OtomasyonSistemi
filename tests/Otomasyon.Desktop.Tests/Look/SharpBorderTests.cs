using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using Otomasyon.Desktop.Look;

namespace Otomasyon.Desktop.Tests.Look;

public sealed partial class SharpBorderTests
{
    /// <summary>Drawn at 100 % first, as in a window that is then moved. From above to below there is no colour but that of the line and of what is in it.</summary>
    [Theory]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2)]
    public async Task Its_line_is_whole_pixels_on_the_screen_it_comes_to(double scale)
    {
        var (colours, thickness) = await LookThread.RunAsync(() =>
        {
            var border = new SharpBorder { BorderBrush = Brushes.Black, BorderThickness = new Thickness(1), UseLayoutRounding = true };
            var picture = Picture.Of(border, new Size(40, 40), scale);
            return (Enumerable.Range(0, picture.Height).Select(y => picture[picture.Width / 2, y]).Distinct().ToList(), border.BorderThickness);
        });

        Assert.Equal([Colors.Black, default], colours);
        Assert.Equal(new Thickness(1), thickness);
    }

    [Fact]
    public void Every_line_in_a_window_is_one_of_its() => Assert.Empty(WindowFiles.With(LineOfWpf()));

    [GeneratedRegex("""<Border\b[^>]*\sBorderThickness=|TargetType="Border"|new Border\b""")]
    private static partial Regex LineOfWpf();
}
