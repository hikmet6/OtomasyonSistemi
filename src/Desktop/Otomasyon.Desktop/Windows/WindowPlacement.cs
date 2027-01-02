using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;

namespace Otomasyon.Desktop.Windows;

/// <summary>Keeps in a file of its own where the main window stood, and puts it there again. Which place is used is the matter of <see cref="WindowPlace"/>.</summary>
public sealed partial class WindowPlacement(string path, ILogger<WindowPlacement> logger)
{
    /// <summary>More than all screens of a desk have together.</summary>
    private const double Most = 100_000;

    private const uint LeaveOrderAndFocus = 0x0014;
    private const uint ComesBackMaximised = 2;

    /// <summary>It began in the taskbar and nobody has seen it yet: what stands in the file still counts.</summary>
    private bool isUnseen;

    /// <summary>
    /// Directly before the window is shown for the first time; it gets its handle here. Without a file it comes to the middle of the main screen, as large as it was designed,
    /// and maximised when it was designed so. Its least size is set here and not by whoever designs it: on a small screen it has to be less, or the window would be
    /// larger than the screen.
    /// </summary>
    public void Restore(Window window)
    {
        var designed = new WindowPlace(0, 0, Pixels(window.Width, 1), Pixels(window.Height, 1), 1, window.WindowState == WindowState.Maximized);
        window.WindowState = WindowState.Normal; // One that is maximised already does not take the place it is to come back to.
        var screens = Screens.All();
        var place = Read() is { } saved ? saved.FitTo(screens) : designed.InTheMiddle(screens);
        window.MinWidth = Math.Min(WindowPlace.LeastWidth, place.Width / place.Scale);
        window.MinHeight = Math.Min(WindowPlace.LeastHeight, place.Height / place.Scale);

        // Twice: a window that comes to a screen with another scale is told so and changes its size by itself, and after that it is there already.
        var handle = new WindowInteropHelper(window).EnsureHandle();
        Put();
        Put();
        if (place.IsMaximised)
        {
            window.WindowState = WindowState.Maximized;
        }

        // Nobody says whether Windows tells a hidden window at once or only when it is shown. So once more then, before anything is drawn.
        window.Dispatcher.BeginInvoke(() =>
        {
            if (window.WindowState == WindowState.Normal)
            {
                Put();
            }
        });

        void Put() => SetWindowPos(handle, 0, place.Left, place.Top, place.Width, place.Height, LeaveOrderAndFocus);
    }

    /// <summary>As <see cref="Restore"/>, but the window begins in the taskbar and takes no keyboard. The first time somebody wants to see it, it comes to its place.</summary>
    public void RestoreToTaskbar(Window window)
    {
        Restore(window);
        var wanted = window.WindowState;
        (window.ShowActivated, window.WindowState, isUnseen) = (false, WindowState.Minimized, true);
        window.StateChanged += ComeBack;

        void ComeBack(object? sender, EventArgs e)
        {
            if (window.WindowState != WindowState.Minimized)
            {
                window.StateChanged -= ComeBack;
                isUnseen = false;
                window.WindowState = wanted;
            }
        }
    }

    /// <summary>In the window's Closing event: afterwards it has no place any more.</summary>
    public void Save(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (isUnseen || handle == 0 || HwndSource.FromHwnd(handle)?.CompositionTarget is not { } target)
        {
            return; // It has no place yet, or none any more.
        }

        // The scale WPF made the units of the next line with.
        var scale = target.TransformToDevice.M11;
        var bounds = window.RestoreBounds;
        var place = new WindowPlace(
            Pixels(bounds.Left, scale), Pixels(bounds.Top, scale), Pixels(bounds.Width, scale), Pixels(bounds.Height, scale), scale, IsMaximised(window));
        try
        {
            File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(place));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "The place of the window cannot be kept");
        }
    }

    private WindowPlace? Read()
    {
        try
        {
            if (JsonSerializer.Deserialize<WindowPlace>(File.ReadAllBytes(path)) is { } place && IsPossible(place))
            {
                return place;
            }

            logger.LogWarning("The place of the window makes no sense and counts as none");
        }
        catch (FileNotFoundException)
        {
            // The first start.
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "The place of the window cannot be read and counts as none");
        }

        return null;
    }

    private static bool IsPossible(WindowPlace place) =>
        Math.Abs((double)place.Left) < Most && Math.Abs((double)place.Top) < Most
        && place.Width is > 0 and < (int)Most && place.Height is > 0 and < (int)Most
        && place.Scale is >= 0.5 and <= 10;

    /// <summary>A window that was closed from the taskbar may have been maximised before it went there.</summary>
    private static bool IsMaximised(Window window)
    {
        if (window.WindowState != WindowState.Minimized)
        {
            return window.WindowState == WindowState.Maximized;
        }

        var state = new Placement { Length = Marshal.SizeOf<Placement>() };
        GetWindowPlacement(new WindowInteropHelper(window).Handle, ref state);
        return (state.Flags & ComesBackMaximised) != 0;
    }

    /// <summary>Zero for a length that was left open.</summary>
    private static int Pixels(double units, double scale) => double.IsNaN(units) ? 0 : (int)Math.Round(units * scale);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint after, int left, int top, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowPlacement(nint window, ref Placement state);

    /// <summary>The beginning of WINDOWPLACEMENT; the rest of its 44 bytes is not looked at.</summary>
    [StructLayout(LayoutKind.Sequential, Size = 44)]
    private struct Placement
    {
        public int Length;
        public uint Flags;
    }
}
