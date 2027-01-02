using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Otomasyon.Desktop.Windows;

namespace Otomasyon.Desktop.Tests.Windows;

[Collection(InFrontTests.Collection)]
public sealed class TitleBarTests(UiThread ui) : IClassFixture<UiThread>
{
    private const uint WholeAsOnTheScreen = 2;

    private static readonly Color Navy = Color.FromRgb(0x17, 0x32, 0x4D);

    private static readonly bool IsWindows11 = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);

    [Fact]
    public void Windows_is_given_our_colours_and_Windows_11_takes_them()
    {
        var given = new List<(int What, int Value)>();
        ui.Run(() =>
        {
            var window = new Window();
            TitleBar.Paint(window, Navy, Colors.Yellow, (handle, what, value) =>
            {
                Assert.Equal(new WindowInteropHelper(window).Handle, handle);
                given.Add((what, value));
                var answer = TitleBar.Set(handle, what, value);
                Assert.Equal(IsWindows11, answer == 0);
                return answer;
            });
            window.Close();
        });

        // DWMWA_CAPTION_COLOR and DWMWA_TEXT_COLOR, each with 0x00BBGGRR.
        Assert.Equal([(35, 0x4D3217), (36, 0x00FFFF)], given);
    }

    /// <summary>Explicit, as it shows two windows for a moment: what Windows makes of the colours is read from their pictures, and it draws only what is shown.</summary>
    [Fact(Explicit = true)]
    public void On_Windows_11_it_has_our_colours_and_on_Windows_10_it_stays_as_it_is()
    {
        var plain = Look(_ => { }, _ => true);
        var painted = Look(window => TitleBar.Paint(window, Navy, Colors.Yellow), seen => !IsWindows11 || seen.Bar == Navy);

        Assert.NotEqual(Navy, plain.Bar);
        Assert.Equal(IsWindows11 ? Navy : plain.Bar, painted.Bar);
        Assert.Equal((false, IsWindows11), (HasYellow(plain.Letters), HasYellow(painted.Letters)));

        // Letters have soft edges: only some of their points have much red and green and hardly any blue.
        static bool HasYellow(HashSet<Color> letters) => letters.Any(colour => colour is { R: > 200, G: > 200, B: < 90 });
    }

    /// <summary>Windows blends the colour in, so it looks again until it sees what it waits for, for five seconds at most.</summary>
    private (Color Bar, HashSet<Color> Letters) Look(Action<Window> paint, Predicate<(Color Bar, HashSet<Color> Letters)> enough) => ui.Run(() =>
    {
        var window = new Window { Title = "MMMMMMMM Otomasyon denemesi", Width = 600, Height = 200, ShowActivated = false };
        paint(window);
        window.Show();
        var tries = 0;
        var seen = (Bar: default(Color), Letters: new HashSet<Color>());
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(200),
            DispatcherPriority.Normal,
            (_, _) =>
            {
                seen = ColoursOf(window);
                frame.Continue = !enough(seen) && ++tries < 25;
            },
            ui.Dispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
        window.Close();
        return seen;
    });

    private static (Color Bar, HashSet<Color> Letters) ColoursOf(Window window)
    {
        var screen = GetDC(0);
        var picture = CreateCompatibleDC(screen);
        var bitmap = CreateCompatibleBitmap(screen, 600, 200);
        var before = SelectObject(picture, bitmap);
        Assert.True(PrintWindow(new WindowInteropHelper(window).Handle, picture, WholeAsOnTheScreen));
        var letters = new HashSet<Color>();
        for (var x = 10; x < 200; x++)
        {
            for (var y = 4; y < 28; y++)
            {
                letters.Add(At(x, y));
            }
        }

        var bar = At(300, 12);
        SelectObject(picture, before);
        DeleteObject(bitmap);
        DeleteDC(picture);
        ReleaseDC(0, screen);
        return (bar, letters);

        Color At(int x, int y)
        {
            var value = GetPixel(picture, x, y);
            return Color.FromRgb((byte)value, (byte)(value >> 8), (byte)(value >> 16));
        }
    }

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(nint window, nint picture, uint how);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint picture);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint picture);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleBitmap(nint picture, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint picture, nint what);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint what);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint picture);

    [DllImport("gdi32.dll")]
    private static extern uint GetPixel(nint picture, int x, int y);
}
