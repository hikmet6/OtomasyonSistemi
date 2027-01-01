using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Otomasyon.Desktop.Windows;

/// <summary>The title bar that Windows draws, in our colours. Windows 10 refuses them, and there it stays as Windows draws it.</summary>
public static partial class TitleBar
{
    private const int BarColour = 35;
    private const int TextColour = 36;

    /// <summary>At any time; before the window is shown nobody sees it change.</summary>
    public static void Paint(Window window, Color bar, Color text) => Paint(window, bar, text, Set);

    /// <summary>Windows tells nobody what colours a window has. What it is given can be looked at here.</summary>
    internal static void Paint(Window window, Color bar, Color text, Func<nint, int, int, int> set)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        _ = set(handle, BarColour, NumberOf(bar)); // The answer of Windows 10 is an error number, and nothing that is missed.
        _ = set(handle, TextColour, NumberOf(text));
    }

    /// <summary>Zero when Windows takes it.</summary>
    internal static int Set(nint window, int what, int value) => DwmSetWindowAttribute(window, what, in value, sizeof(int));

    /// <summary>Windows counts a colour from the other end.</summary>
    private static int NumberOf(Color colour) => colour.R | (colour.G << 8) | (colour.B << 16);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint window, int attribute, in int value, int size);
}
