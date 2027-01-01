using Otomasyon.Desktop.Windows;

namespace Otomasyon.Desktop.Tests.Windows;

/// <summary>The rule alone: made-up screens and no window.</summary>
public sealed class WindowPlaceTests
{
    /// <summary>1920x1080 at 100 %, the taskbar below.</summary>
    private static readonly ScreenArea Main = new(0, 0, 1920, 1040, 1, IsMain: true);

    /// <summary>To the right of it, 2560x1440 at 125 %.</summary>
    private static readonly ScreenArea Right = new(1920, 0, 2560, 1390, 1.25, IsMain: false);

    /// <summary>To the left of it and lower: its pixels count below zero.</summary>
    private static readonly ScreenArea Left = new(-1600, 200, 1600, 860, 1, IsMain: false);

    private static readonly ScreenArea[] All = [Right, Main, Left];

    [Theory]
    [InlineData(100, 50, 1200, 800, 1)]
    [InlineData(-8, 0, 1400, 1000, 1)]
    [InlineData(2000, 60, 1600, 1000, 1.25)]
    [InlineData(-1500, 250, 1200, 700, 1)]
    public void On_a_screen_that_is_there_it_is_used_as_it_is(int left, int top, int width, int height, double scale)
    {
        foreach (var maximised in new[] { false, true })
        {
            var place = new WindowPlace(left, top, width, height, scale, maximised);
            Assert.Equal(place, place.FitTo(All));
        }
    }

    [Fact]
    public void Where_its_screen_is_gone_it_comes_to_the_middle_of_the_main_one_as_large_as_it_was()
    {
        // 1600x1000 pixels at 125 % are 1280x800 units, and so many pixels at 100 %.
        Assert.Equal(new WindowPlace(320, 120, 1280, 800, 1, true), new WindowPlace(2000, 60, 1600, 1000, 1.25, true).FitTo([Main]));
        Assert.Equal(new WindowPlace(360, 170, 1200, 700, 1, false), new WindowPlace(-1500, 250, 1200, 700, 1, false).FitTo([Right, Main]));
    }

    /// <summary>200 of the title bar across, and the half of its 32 down; above, below and beside the screen, and behind the taskbar.</summary>
    [Theory]
    [InlineData(1720, 100, true)]
    [InlineData(1721, 100, false)]
    [InlineData(-1000, 100, true)]
    [InlineData(-1001, 100, false)]
    [InlineData(100, -16, true)]
    [InlineData(100, -17, false)]
    [InlineData(100, 1024, true)]
    [InlineData(100, 1025, false)]
    [InlineData(100, -500, false)]
    [InlineData(5000, 5000, false)]
    public void Enough_of_the_title_bar_has_to_be_seen(int left, int top, bool used)
    {
        var place = new WindowPlace(left, top, 1200, 800, 1, false);

        Assert.Equal(used ? place : new WindowPlace(360, 120, 1200, 800, 1, false), place.FitTo([Main]));
    }

    [Fact]
    public void At_another_scale_as_much_of_the_title_bar_counts_as_can_be_taken_hold_of_there()
    {
        // 200 units are 250 pixels at 125 %.
        var screens = new[] { Main with { Scale = 1.25 } };
        var place = new WindowPlace(1670, 100, 1400, 900, 1.25, false);

        Assert.Equal(place, place.FitTo(screens));
        Assert.Equal(260, (place with { Left = 1671 }).FitTo(screens).Left);
    }

    /// <summary>It lies on both; the one that shows more of its title bar gives the scale.</summary>
    [Theory]
    [InlineData(1000, 1)]
    [InlineData(1700, 1.25)]
    public void Between_two_screens_it_belongs_to_the_one_that_shows_more_of_it(int left, double scale)
    {
        var fitted = new WindowPlace(left, 100, 1500, 800, scale, false).FitTo(All);

        Assert.Equal(scale, fitted.Scale);
        Assert.Equal(left, fitted.Left);
    }

    [Theory]
    [InlineData(100, 50, 300, 200, 100, 50, 1024, 640)]
    [InlineData(1600, 700, 1000, 300, 896, 400, 1024, 640)]
    [InlineData(100, 50, 3000, 2000, 0, 0, 1920, 1040)]
    [InlineData(100, 50, 1200, 2000, 100, 0, 1200, 1040)]
    public void It_is_never_smaller_than_the_least_nor_larger_than_the_screen_and_then_lies_on_it(
        int left, int top, int width, int height, int newLeft, int newTop, int newWidth, int newHeight) =>
        Assert.Equal(
            new WindowPlace(newLeft, newTop, newWidth, newHeight, 1, false),
            new WindowPlace(left, top, width, height, 1, false).FitTo([Main]));

    [Fact]
    public void The_least_is_counted_in_units_and_not_in_pixels() =>
        Assert.Equal(
            new WindowPlace(2000, 100, 1280, 800, 1.25, false),
            new WindowPlace(2000, 100, 500, 400, 1.25, false).FitTo(All));

    /// <summary>1366x768 at 125 % has room for 1092x582 units: not for the least height, and the screen is what counts.</summary>
    [Fact]
    public void On_a_screen_with_no_room_for_the_least_it_is_as_large_as_the_screen()
    {
        var small = new ScreenArea(0, 0, 1366, 728, 1.25, IsMain: true);

        Assert.Equal(new WindowPlace(0, 0, 1366, 728, 1.25, false), new WindowPlace(100, 50, 1600, 900, 1, false).FitTo([small]));
        Assert.Equal(new WindowPlace(43, 0, 1280, 728, 1.25, false), new WindowPlace(0, 0, 100, 100, 1, false).InTheMiddle([small]));
    }

    /// <summary>Somebody chose 125 % for a screen that had 100 %: as large in units, more pixels, and the buttons stay on the screen.</summary>
    [Fact]
    public void After_a_change_of_scale_it_is_as_large_as_before_to_the_eye()
    {
        var place = new WindowPlace(600, 200, 1200, 700, 1, false);
        var larger = place.FitTo([Main with { Scale = 1.25 }]);

        Assert.Equal(new WindowPlace(420, 165, 1500, 875, 1.25, false), larger);
        Assert.Equal((1200, 700), SizeOf(larger.FitTo([Main])));
    }

    [Fact]
    public void Without_a_file_it_stands_in_the_middle_of_the_main_screen()
    {
        Assert.Equal(new WindowPlace(320, 120, 1280, 800, 1, false), new WindowPlace(0, 0, 1280, 800, 1, false).InTheMiddle(All));
        Assert.Equal(new WindowPlace(2240, 195, 1920, 1000, 1.25, true), new WindowPlace(0, 0, 1536, 800, 1, true).InTheMiddle([Main with { IsMain = false }, Right with { IsMain = true }]));
    }

    [Fact]
    public void Without_any_screen_it_stays_as_it_is()
    {
        var place = new WindowPlace(1, 2, 3, 4, 1, true);

        Assert.Equal((place, place), (place.FitTo([]), place.InTheMiddle([])));
    }

    /// <summary>Whatever the file says and whatever screens there are: on one of them, not larger than it, and the title bar can be taken hold of.</summary>
    [Fact]
    public void However_it_was_it_can_always_be_used()
    {
        var random = new Random(20270101);
        for (var i = 0; i < 100_000; i++)
        {
            var screens = new List<ScreenArea>();
            for (var (n, at) = (random.Next(1, 4), random.Next(-4000, 1)); n > 0; n--)
            {
                var screen = new ScreenArea(at, random.Next(-500, 500), random.Next(1024, 3841), random.Next(560, 2161), random.Next(4, 13) / 4.0, IsMain: n == 1);
                screens.Add(screen);
                at += screen.Width;
            }

            var place = new WindowPlace(
                random.Next(-6000, 9000), random.Next(-3000, 4000), random.Next(1, 9000), random.Next(1, 5000), random.Next(4, 13) / 4.0, random.Next(2) == 0);

            var fitted = place.FitTo(screens);

            Assert.Equal(place.IsMaximised, fitted.IsMaximised);
            Assert.Contains(screens, screen =>
                fitted.Scale == screen.Scale
                && fitted.Width <= screen.Width && fitted.Height <= screen.Height
                && fitted.Width >= Math.Min(1024 * screen.Scale, screen.Width) && fitted.Height >= Math.Min(640 * screen.Scale, screen.Height)
                && Math.Min(fitted.Left + fitted.Width, screen.Left + screen.Width) - Math.Max(fitted.Left, screen.Left) >= Math.Min(200, screen.Width)
                && fitted.Top >= screen.Top - 48 && fitted.Top < screen.Top + screen.Height);
            Assert.Equal(fitted, fitted.FitTo(screens));
        }
    }

    private static (int Width, int Height) SizeOf(WindowPlace place) => (place.Width, place.Height);
}
