using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Otomasyon.Desktop.Windows;

/// <summary>Whether a window is the one before the person, and how it gets there.</summary>
public static partial class InFront
{
    private const int AsItWas = 9;

    /// <summary>
    /// Whether the person works in this window now. <see cref="Window.IsActive"/> does not say that: it is true as well for the one that would have the keys
    /// if the program were in front. WPF makes a window that when a dialog over it closes, also while the person is in another program.
    /// </summary>
    public static bool Is(Window window) => new WindowInteropHelper(window).Handle is var handle and not 0 && GetForegroundWindow() == handle;

    /// <summary>Out of the taskbar and to the front.</summary>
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

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint window, int how);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial nint GetLastActivePopup(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);
}
