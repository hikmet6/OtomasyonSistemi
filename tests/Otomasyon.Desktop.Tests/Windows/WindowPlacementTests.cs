using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Tests.Logging;
using Otomasyon.Desktop.Windows;

namespace Otomasyon.Desktop.Tests.Windows;

/// <summary>The part that talks to Windows. A window has its place before anybody sees it, so none is shown here but in the one test that says why.</summary>
[Collection(InFrontTests.Collection)]
public sealed class WindowPlacementTests : IClassFixture<UiThread>, IDisposable
{
    private const int Moved = 0x47;
    private const uint ComesBackMaximised = 2;
    private const uint Hidden = 0;

    private readonly TempFolder temp = new();
    private readonly RecordingLogger<WindowPlacement> logger = new();
    private readonly UiThread ui;
    private readonly WindowPlacement placement;

    public WindowPlacementTests(UiThread ui)
    {
        this.ui = ui;
        placement = new WindowPlacement(Path, logger);
    }

    private string Path => temp.Of("pencere.json");

    public void Dispose() => temp.Dispose();

    [Fact]
    public void The_next_window_stands_where_the_last_one_was_closed()
    {
        Use(window => Move(window, 137, 41, 1311, 777));

        Assert.Equal((new Int32Rect(137, 41, 1311, 777), WindowState.Normal), Use(window => (PlaceOf(window), window.WindowState)));
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public void One_that_was_maximised_is_so_again_and_goes_back_to_its_place()
    {
        Close(WindowState.Maximized);

        Assert.Equal(WindowState.Maximized, Use(window => window.WindowState));
        Use(window =>
        {
            window.WindowState = WindowState.Normal;
            Assert.Equal(new Int32Rect(137, 41, 1311, 777), PlaceOf(window));
        });
        Assert.Equal(WindowState.Normal, Use(window => window.WindowState));
    }

    /// <summary>Somebody closes it from the taskbar. It must not start down there, where nobody sees it.</summary>
    [Theory]
    [InlineData(WindowState.Normal)]
    [InlineData(WindowState.Maximized)]
    public void One_that_was_closed_while_minimised_comes_back_as_it_was_before(WindowState before)
    {
        Close(WindowState.Minimized, wasMaximised: before == WindowState.Maximized);

        Assert.Equal((before, new Int32Rect(137, 41, 1311, 777)), Use(window => (window.WindowState, PlaceOf(window))));
    }

    /// <summary>Explicit, as it shows two windows for a moment: only on the screen does Windows itself send one to the taskbar and let the next fill the screen.</summary>
    [Fact(Explicit = true)]
    public void On_the_screen_one_that_went_to_the_taskbar_maximised_fills_the_screen_again()
    {
        Use(window =>
        {
            window.Show();
            Move(window, 137, 41, 1311, 777);
            window.WindowState = WindowState.Maximized;
            window.WindowState = WindowState.Minimized;
        });

        var next = ui.Run(() =>
        {
            var window = Designed();
            placement.Restore(window);
            window.Show();
            return window;
        });
        ui.Settle();

        ui.Run(() =>
        {
            Assert.Equal(WindowState.Maximized, next.WindowState);
            Assert.InRange(PlaceOf(next).Width, SystemParameters.WorkArea.Width, double.MaxValue);
            Assert.Equal(new Rect(137, 41, 1311, 777), next.RestoreBounds);
            next.Close();
        });
    }

    /// <summary>The program restarted by itself, perhaps more than once before somebody comes back to it.</summary>
    [Fact]
    public void One_that_began_in_the_taskbar_and_was_never_looked_at_keeps_the_place_of_the_last_one()
    {
        Close(WindowState.Maximized);
        var kept = File.ReadAllText(Path);

        ui.Run(() =>
        {
            var window = Designed();
            placement.RestoreToTaskbar(window);
            Assert.Equal((WindowState.Minimized, false), (window.WindowState, window.ShowActivated));
            Assert.False(IsWindowVisible(new WindowInteropHelper(window).Handle));
            placement.Save(window);
            window.Close();
        });

        Assert.Equal(kept, File.ReadAllText(Path));
    }

    /// <summary>Explicit, as it shows a window for a moment: that it does not come to the front by itself, and fills the screen when somebody wants to see it.</summary>
    [Theory(Explicit = true)]
    [InlineData(WindowState.Normal)]
    [InlineData(WindowState.Maximized)]
    public void On_the_screen_one_that_begins_in_the_taskbar_leaves_the_keyboard_and_comes_to_its_place_when_it_is_wanted(WindowState before)
    {
        Close(before);
        var window = ui.Run(() =>
        {
            var made = Designed();
            placement.RestoreToTaskbar(made);
            made.Show();
            return made;
        });
        ui.Settle();
        ui.Run(() => Assert.Equal((WindowState.Minimized, false), (window.WindowState, window.IsActive)));

        ui.Run(() => InFront.Bring(window));
        ui.Settle();

        ui.Run(() =>
        {
            Assert.Equal((before, new Rect(137, 41, 1311, 777)), (window.WindowState, window.RestoreBounds));
            window.Closing += (_, _) => placement.Save(window);
            window.Close();
        });
        Assert.Contains($"\"IsMaximised\":{(before == WindowState.Maximized ? "true" : "false")}", File.ReadAllText(Path));
    }

    [Theory]
    [InlineData(WindowState.Normal)]
    [InlineData(WindowState.Maximized)]
    public void The_first_time_it_is_as_it_was_designed_in_the_middle(WindowState designed)
    {
        Use(
            window =>
            {
                Assert.Equal(designed, window.WindowState);
                var (place, area) = (window.RestoreBounds, SystemParameters.WorkArea);
                Assert.Equal((1200, 700), (place.Width, place.Height));
                Assert.InRange(place.X + 600 - (area.Left + (area.Width / 2)), -1, 1);
                Assert.InRange(place.Y + 350 - (area.Top + (area.Height / 2)), -1, 1);
            },
            () => new Window { WindowState = designed, Width = 1200, Height = 700 });
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public void Without_a_size_of_its_own_it_has_the_least()
    {
        Assert.Equal((1024, 640), Use(window => (PlaceOf(window).Width, PlaceOf(window).Height), () => new Window()));
        Assert.Equal((1024, 640), Use(window =>
        {
            (window.Width, window.Height) = (300, 200);
            return (PlaceOf(window).Width, PlaceOf(window).Height);
        }));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"Left\":100,\"Top\":50,\"Wid")]
    [InlineData("{\"Left\":100,\"Top\":50,\"Width\":1200,\"Height\":800}")]
    [InlineData("{\"Left\":100,\"Top\":50,\"Width\":-1200,\"Height\":800,\"Scale\":1}")]
    [InlineData("{\"Left\":-2147483648,\"Top\":50,\"Width\":1200,\"Height\":800,\"Scale\":1}")]
    [InlineData("{\"Left\":100,\"Top\":50,\"Width\":2147483647,\"Height\":800,\"Scale\":1}")]
    [InlineData("{\"Left\":100,\"Top\":50,\"Width\":1200,\"Height\":800,\"Scale\":0}")]
    [InlineData("{\"Left\":100,\"Top\":50,\"Width\":1200,\"Height\":800,\"Scale\":\"bir\"}")]
    [InlineData("\0\0\0\0\0\0\0\0")]
    public void A_damaged_file_counts_as_none(string content)
    {
        var middle = PlaceAtStart();
        File.WriteAllText(Path, content);

        Assert.Equal(middle, PlaceAtStart());
        Assert.Equal(LogLevel.Warning, Assert.Single(logger.Entries).Level);
    }

    [Fact]
    public void After_a_damaged_one_the_next_file_is_whole()
    {
        File.WriteAllText(Path, "");
        Use(window => Move(window, 137, 41, 1311, 777));

        Assert.Equal(new Int32Rect(137, 41, 1311, 777), PlaceAtStart());
        Assert.Single(logger.Entries);
    }

    /// <summary>
    /// Told that its new screen has another scale, a window changes its size by itself, and would come back larger with every start. This computer may have one
    /// screen only, so here it does that of its own accord: while it is put in its place, or after that, as if Windows told it only when it is shown.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void One_that_changes_its_size_on_the_way_is_put_right(bool atOnce, bool maximised)
    {
        File.WriteAllText(
            Path, $$"""{"Left":137,"Top":41,"Width":1311,"Height":777,"Scale":1,"IsMaximised":{{(maximised ? "true" : "false")}}}""");
        var window = ui.Run(() =>
        {
            var made = new Growing(atOnce);
            placement.Restore(made);
            if (!atOnce)
            {
                made.Grow();
            }

            return made;
        });
        ui.Settle();

        ui.Run(() =>
        {
            Assert.True(window.HasGrown);
            Assert.Equal(maximised ? WindowState.Maximized : WindowState.Normal, window.WindowState);
            Assert.Equal(new Int32Rect(137, 41, 1311, 777), PlaceOf(window));
            window.Close();
        });
    }

    /// <summary>It is shown by the time it is put right once more, and fills the screen. Here it gets another size in place of that one.</summary>
    [Fact]
    public void One_that_fills_the_screen_goes_on_doing_so()
    {
        Close(WindowState.Maximized);
        var window = ui.Run(() =>
        {
            var made = Designed();
            placement.Restore(made);
            Move(made, 0, 0, 1400, 800);
            return made;
        });
        ui.Settle();

        ui.Run(() =>
        {
            Assert.Equal(new Int32Rect(0, 0, 1400, 800), PlaceOf(window));
            window.Close();
        });
    }

    [Fact]
    public void One_that_has_no_place_yet_or_is_closed_already_leaves_the_file_as_it_was()
    {
        ui.Run(() =>
        {
            var window = new Window();
            placement.Save(window);
            placement.Restore(window);
            window.Close();
            placement.Save(window);
        });

        Assert.Empty(temp.Files());
    }

    [Fact]
    public void A_place_on_no_screen_is_not_used()
    {
        var middle = PlaceAtStart();
        File.WriteAllText(Path, "{\"Left\":30000,\"Top\":50,\"Width\":1200,\"Height\":700,\"Scale\":1,\"IsMaximised\":false}");

        Assert.Equal(middle, PlaceAtStart());
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public void A_file_that_cannot_be_written_stops_nobody_from_closing()
    {
        Directory.CreateDirectory(Path);

        Use(PlaceOf);

        Assert.Equal(2, logger.Entries.Count); // Neither read nor written.
    }

    /// <summary>It is put in its place before anybody sees it, and does not jump there.</summary>
    private Int32Rect PlaceAtStart() => ui.Run(() =>
    {
        var window = Designed();
        placement.Restore(window);
        Assert.False(IsWindowVisible(new WindowInteropHelper(window).Handle));
        var place = PlaceOf(window);
        window.Close();
        return place;
    });

    private void Use(Action<Window> use, Func<Window>? design = null) => Use(
        window =>
        {
            use(window);
            return true;
        },
        design);

    /// <summary>The life of a main window, without what is seen of it: put in its place, used, closed with its place kept.</summary>
    private T Use<T>(Func<Window, T> use, Func<Window>? design = null) => ui.Run(() =>
    {
        var window = (design ?? Designed)();
        placement.Restore(window);
        window.Closing += (_, _) => placement.Save(window);
        var result = use(window);
        window.Close();
        return result;
    });

    /// <summary>Closes one that stood at 137, 41 before it came into this state. It is made in it: without being shown a window does not get there later.</summary>
    private void Close(WindowState state, bool wasMaximised = false) => ui.Run(() =>
    {
        var window = new Window { Left = 137, Top = 41, Width = 1311, Height = 777, WindowState = state };
        var handle = new WindowInteropHelper(window).EnsureHandle();
        if (wasMaximised)
        {
            // What Windows notes by itself when it sends a maximised one to the taskbar.
            var placed = new Placement { Length = Marshal.SizeOf<Placement>() };
            GetWindowPlacement(handle, ref placed);
            (placed.Flags, placed.Show) = (ComesBackMaximised, Hidden);
            SetWindowPlacement(handle, placed);
        }

        placement.Save(window);
        window.Close();
    });

    private static Window Designed() => new() { Title = "Otomasyon denemesi", Width = 1200, Height = 700 };

    private static void Move(Window window, int left, int top, int width, int height) =>
        SetWindowPos(new WindowInteropHelper(window).Handle, 0, left, top, width, height, 0x14);

    private static Int32Rect PlaceOf(Window window)
    {
        GetWindowRect(new WindowInteropHelper(window).Handle, out var edges);
        return new Int32Rect(edges.Left, edges.Top, edges.Right - edges.Left, edges.Bottom - edges.Top);
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int left, int top, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out Edges edges);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern bool GetWindowPlacement(nint window, ref Placement placed);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPlacement(nint window, in Placement placed);

    /// <summary>The beginning of WINDOWPLACEMENT; the rest of its 44 bytes is given back as it came.</summary>
    [StructLayout(LayoutKind.Sequential, Size = 44)]
    private struct Placement
    {
        public int Length;
        public uint Flags;
        public uint Show;
    }

    private struct Edges
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private sealed class Growing(bool whenMoved) : Window
    {
        public bool HasGrown { get; private set; }

        public void Grow()
        {
            HasGrown = true;
            var place = PlaceOf(this);
            Move(this, place.X, place.Y, place.Width * 5 / 4, place.Height * 5 / 4);
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(Listen);
        }

        private nint Listen(nint window, int message, nint first, nint second, ref bool handled)
        {
            if (message == Moved && whenMoved && !HasGrown)
            {
                Grow();
            }

            return 0;
        }
    }
}
