using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Otomasyon.Desktop.Windows;

/// <summary>Brings a window before the person: out of the taskbar and to the front.</summary>
public static partial class InFront
{
    private const int AsItWas = 9;

    public static void Bring(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (IsIconic(handle))
        {
            // Not WindowState.Normal: one that filled the screen before fills it again.
            ShowWindow(handle, AsItWas);
        }

        // While a question is open over the window, that one takes the keys and not the window.
        SetForegroundWindow(GetLastActivePopup(handle));
    }

    /// <summary>
    /// Whether the person is in it. Not Window.IsActive: WPF also calls a window active that got the place of a closed one of ours while another program is in front.
    /// </summary>
    public static bool Has(Window window) => new WindowInteropHelper(window).Handle is var handle and not 0 && GetForegroundWindow() == handle;

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint window, int how);

    [LibraryImport("user32.dll")]
    private static partial nint GetLastActivePopup(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);
}
