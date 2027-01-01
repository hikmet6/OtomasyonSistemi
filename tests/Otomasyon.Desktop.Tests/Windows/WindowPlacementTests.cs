using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Tests.Logging;
using Otomasyon.Desktop.Tests.Start;
using Otomasyon.Desktop.Windows;

namespace Otomasyon.Desktop.Tests.Windows;

/// <summary>The part that talks to Windows, with real windows on the screens of this computer.</summary>
public sealed class WindowPlacementTests : IClassFixture<UiThread>, IDisposable
{
    private const int Moved = 0x47;
    private const int Shown = 0x18;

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

    [Fact(Explicit = true)]
    public void The_next_window_stands_where_the_last_one_was_closed()
    {
        Use(window => Move(window, 137, 41, 1311, 777));

        Assert.Equal((new Int32Rect(137, 41, 1311, 777), WindowState.Normal), Use(window => (PlaceOf(window), window.WindowState)));
        Assert.Empty(logger.Entries);
    }

    [Fact(Explicit = true)]
    public void One_that_was_maximised_is_so_again_and_goes_back_to_its_place()
    {
        Use(window =>
        {
            Move(window, 137, 41, 1311, 777);
            window.WindowState = WindowState.Maximized;
        });

        Assert.Equal(WindowState.Maximized, Use(window => window.WindowState));
        Use(window =>
        {
            window.WindowState = WindowState.Normal;
            Assert.Equal(new Int32Rect(137, 41, 1311, 777), PlaceOf(window));
        });
        Assert.Equal(WindowState.Normal, Use(window => window.WindowState));
    }

    /// <summary>Somebody closes it from the taskbar. It must not start down there, where nobody sees it.</summary>
    [Theory(Explicit = true)]
    [InlineData(WindowState.Normal)]
    [InlineData(WindowState.Maximized)]
    public void One_that_was_closed_while_minimised_comes_back_as_it_was_before(WindowState before)
    {
        Use(window =>
        {
            Move(window, 137, 41, 1311, 777);
            window.WindowState = before;
            window.WindowState = WindowState.Minimized;
        });

        Assert.Equal((before, new Rect(137, 41, 1311, 777)), Use(window => (window.WindowState, window.RestoreBounds)));
    }

    [Theory(Explicit = true)]
    [InlineData(WindowState.Normal)]
    [InlineData(WindowState.Maximized)]
    public void The_first_time_it_is_as_it_was_designed_in_the_middle(WindowState designed)
    {
        Use(
            window =>
            {
                Assert.Equal(designed, window.WindowState);
                window.WindowState = WindowState.Normal;
                var (place, area) = (PlaceOf(window), SystemParameters.WorkArea);
                Assert.Equal((1200, 700), (place.Width, place.Height));
                Assert.InRange(place.X + 600 - (area.Left + (area.Width / 2)), -1, 1);
                Assert.InRange(place.Y + 350 - (area.Top + (area.Height / 2)), -1, 1);
            },
            () => new Window { WindowState = designed, Width = 1200, Height = 700 });
        Assert.Empty(logger.Entries);
    }

    [Fact(Explicit = true)]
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

    [Fact(Explicit = true)]
    public void After_a_damaged_one_the_next_file_is_whole()
    {
        File.WriteAllText(Path, "");
        Use(window => Move(window, 137, 41, 1311, 777));

        Assert.Equal(new Int32Rect(137, 41, 1311, 777), PlaceAtStart());
        Assert.Single(logger.Entries);
    }

    /// <summary>
    /// Told that its new screen has another scale, a window changes its size by itself, and would come back larger with every start. This computer may have one
    /// screen only, so here the window does it on a cue: when it is moved, or when it is shown.
    /// </summary>
    [Theory(Explicit = true)]
    [InlineData(Moved, false)]
    [InlineData(Moved, true)]
    [InlineData(Shown, false)]
    public void One_that_changes_its_size_on_the_way_is_put_right(int cue, bool maximised)
    {
        File.WriteAllText(
            Path, $$"""{"Left":137,"Top":41,"Width":1311,"Height":777,"Scale":1,"IsMaximised":{{(maximised ? "true" : "false")}}}""");
        var window = ui.Run(() =>
        {
            var made = new GrowsOnCue(cue);
            placement.Restore(made);
            made.Show();
            return made;
        });
        ui.Settle();

        ui.Run(() =>
        {
            Assert.True(window.HasGrown);
            Assert.Equal(maximised ? WindowState.Maximized : WindowState.Normal, window.WindowState);
            window.WindowState = WindowState.Normal;
            Assert.Equal(new Int32Rect(137, 41, 1311, 777), PlaceOf(window));
            window.Close();
        });
    }

    [Fact]
    public void One_that_was_never_shown_or_is_closed_already_leaves_the_file_as_it_was()
    {
        ui.Run(() =>
        {
            var window = new Window();
            placement.Restore(window);
            placement.Save(window);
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

    [Fact(Explicit = true)]
    public void A_file_that_cannot_be_written_stops_nobody_from_closing()
    {
        Directory.CreateDirectory(Path);

        Use(PlaceOf);

        Assert.Equal(2, logger.Entries.Count); // Neither read nor written.
    }

    /// <summary>It is put in its place before anybody sees it, and does not jump there.</summary>
    private Int32Rect PlaceAtStart() => ui.Run(() =>
    {
        var window = new Window { Width = 1200, Height = 700 };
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

    /// <summary>The life of a main window: put in its place, shown, used, closed with its place kept.</summary>
    private T Use<T>(Func<Window, T> use, Func<Window>? design = null) => ui.Run(() =>
    {
        var window = design is null ? new Window { Width = 1200, Height = 700 } : design();
        placement.Restore(window);
        window.Show();
        window.Closing += (_, _) => placement.Save(window);
        var result = use(window);
        window.Close();
        return result;
    });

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

    private struct Edges
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private sealed class GrowsOnCue(int cue) : Window
    {
        public bool HasGrown { get; private set; }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(Listen);
        }

        private nint Listen(nint window, int message, nint first, nint second, ref bool handled)
        {
            if (message == cue && !HasGrown)
            {
                HasGrown = true;
                var place = PlaceOf(this);
                Move(this, place.X, place.Y, place.Width * 5 / 4, place.Height * 5 / 4);
            }

            return 0;
        }
    }
}
