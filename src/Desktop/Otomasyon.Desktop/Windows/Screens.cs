using System.Runtime.InteropServices;

namespace Otomasyon.Desktop.Windows;

/// <summary>A screen: the part of it that is there for programs, without the taskbar, in pixels counted over all screens together, and its scale.</summary>
public sealed record ScreenArea(int Left, int Top, int Width, int Height, double Scale, bool IsMain);

internal static partial class Screens
{
    private const double PixelsPerUnitAt100Percent = 96;
    private const int EffectiveDpi = 0;
    private const uint MainScreen = 1;

    private delegate bool OnScreen(nint screen, nint context, nint edges, nint parameter);

    public static IReadOnlyList<ScreenArea> All()
    {
        var all = new List<ScreenArea>();
        EnumDisplayMonitors(
            0,
            0,
            (screen, _, _, _) =>
            {
                all.Add(AreaOf(screen));
                return true;
            },
            0);
        return all;
    }

    private static ScreenArea AreaOf(nint screen)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        GetMonitorInfo(screen, ref info);
        _ = GetDpiForMonitor(screen, EffectiveDpi, out var dpi, out _);
        var area = info.WorkArea;
        return new ScreenArea(
            area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top, dpi / PixelsPerUnitAt100Percent, (info.Flags & MainScreen) != 0);
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayMonitors(nint context, nint clip, OnScreen found, nint parameter);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfo(nint screen, ref MonitorInfo info);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(nint screen, int kind, out uint across, out uint down);

    private struct Edges
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private struct MonitorInfo
    {
        public int Size;
        public Edges Whole;
        public Edges WorkArea;
        public uint Flags;
    }
}
