using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>What an element looks like, pixel by pixel, without a window: at 100 % or as on a screen with a larger scale.</summary>
internal sealed class Picture
{
    private readonly byte[] _pixels;

    private Picture(int width, int height, byte[] pixels) => (Width, Height, _pixels) = (width, height, pixels);

    public int Width { get; }

    public int Height { get; }

    /// <summary>The colour of a pixel; transparent where nothing was drawn.</summary>
    public Color this[int x, int y]
    {
        get
        {
            var at = ((y * Width) + x) * 4;
            return Color.FromArgb(_pixels[at + 3], _pixels[at + 2], _pixels[at + 1], _pixels[at]);
        }
    }

    /// <summary>How far the two pixels that differ most are from each other, in one of their colours: 0 when the pictures are the same, 255 for black and white.</summary>
    public int Difference(Picture other) => _pixels.Zip(other._pixels, (one, another) => Math.Abs(one - another)).Max();

    /// <param name="element">An element without a parent.</param>
    /// <param name="size">The room it gets, in the units of WPF.</param>
    /// <param name="scale">The scale of the screen: 1.25 is 125 %.</param>
    public static Picture Of(FrameworkElement element, Size size, double scale = 1)
    {
        Themed.Lay(element, size, scale);

        var bitmap = new RenderTargetBitmap((int)Math.Round(size.Width * scale), (int)Math.Round(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        return new Picture(bitmap.PixelWidth, bitmap.PixelHeight, pixels);
    }

    /// <summary>The middle of everything that was drawn, each pixel counted by how much of it is covered.</summary>
    public Point Middle()
    {
        double all = 0, x = 0, y = 0;
        for (var row = 0; row < Height; row++)
        {
            for (var column = 0; column < Width; column++)
            {
                double covered = this[column, row].A;
                all += covered;
                x += covered * (column + 0.5);
                y += covered * (row + 0.5);
            }
        }

        return new Point(x / all, y / all);
    }
}
