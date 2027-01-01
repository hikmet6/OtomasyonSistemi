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
    public static void Paint(Window window, Color bar, Color text)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        Set(handle, BarColour, bar);
        Set(handle, TextColour, text);
    }

    private static void Set(nint window, int what, Color colour)
    {
        var value = colour.R | (colour.G << 8) | (colour.B << 16); // Windows counts a colour from the other end.
        _ = DwmSetWindowAttribute(window, what, in value, sizeof(int)); // The answer of Windows 10 is an error number, and nothing that is missed.
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint window, int attribute, in int value, int size);
}
