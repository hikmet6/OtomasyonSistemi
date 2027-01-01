using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Otomasyon.Desktop.Look;
using Icons = MudBlazor.Icons;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>How an icon stands on the screen: its colour, its size and its place.</summary>
public sealed class MaterialIconTests
{
    private static readonly Color Ink = Color.FromRgb(0x1F, 0x6F, 0xB2);

    public static MatrixTheoryData<int, int, double> SidesRoomsAndScales => new([16, 18, 20, 24], [24, 27, 28, 36], [1, 1.25, 1.5]);

    [Fact]
    public async Task An_icon_has_the_colour_of_the_text_around_it_also_when_that_changes()
    {
        var (before, after) = await LookThread.RunAsync(() =>
        {
            var around = new Border { Child = new MaterialIcon { Icon = Square } };
            TextElement.SetForeground(around, Brushes.Black);
            var first = Picture.Of(around, new Size(24, 24))[12, 12];
            TextElement.SetForeground(around, new SolidColorBrush(Ink));
            return (first, Picture.Of(around, new Size(24, 24))[12, 12]);
        });

        Assert.Equal(Colors.Black, before);
        Assert.Equal(Ink, after);
    }

    [Fact]
    public async Task The_second_tone_is_the_same_colour_but_paler()
    {
        var pixel = await LookThread.RunAsync(() => Picture.Of(new MaterialIcon { Icon = $"""<g opacity=".3">{Square}</g>""" }, new Size(24, 24))[12, 12]);

        Assert.InRange(pixel.A, 0.3 * 255 - 1, 0.3 * 255 + 1);
    }

    /// <summary>Half a pixel is the price when an odd room takes an even icon; a whole one looks crooked. The rest of the allowance is the smoothing of edges.</summary>
    [Theory]
    [MemberData(nameof(SidesRoomsAndScales))]
    public async Task An_icon_stands_in_the_middle(int side, int room, double scale)
    {
        var (picture, middle) = await LookThread.RunAsync(() =>
        {
            var drawn = Picture.Of(new Border { Child = new MaterialIcon { Icon = Icons.Material.Filled.Add, Width = side }, UseLayoutRounding = true }, new Size(room, room), scale);
            return (drawn, drawn.Middle());
        });

        Assert.InRange(middle.X - (picture.Width / 2.0), -0.6, 0.6);
        Assert.InRange(middle.Y - (picture.Height / 2.0), -0.6, 0.6);
    }

    /// <summary>At its own size every edge of this icon lies on a whole pixel, in the middle of an odd room too: no pixel is half covered.</summary>
    [Theory]
    [InlineData(24, 24)]
    [InlineData(24, 27)]
    [InlineData(27, 24)]
    public async Task At_its_own_size_an_icon_has_sharp_edges(int width, int height)
    {
        var halves = await LookThread.RunAsync(() =>
        {
            var picture = Picture.Of(new MaterialIcon { Icon = Icons.Material.Filled.Add, Width = width, Height = height }, new Size(width, height));
            return Enumerable.Range(0, picture.Height).SelectMany(y => Enumerable.Range(0, picture.Width).Select(x => picture[x, y].A)).Count(covered => covered is > 0 and < 255);
        });

        Assert.Equal(0, halves);
    }

    [Theory]
    [InlineData(null, 24)]
    [InlineData(18.0, 18)]
    [InlineData(48.0, 48)]
    public async Task An_icon_is_as_large_as_its_width_or_24(double? width, double expected)
    {
        var size = await LookThread.RunAsync(() =>
        {
            var icon = new MaterialIcon { Icon = Square, Width = width ?? double.NaN };
            icon.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return icon.DesiredSize;
        });

        Assert.Equal(new Size(expected, expected), size);
    }

    private const string Square = """<path d="M0 0h24v24H0z"/>""";
}
