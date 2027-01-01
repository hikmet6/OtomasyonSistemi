using Otomasyon.Desktop.Look;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>The arithmetic of the tab strip: every width from 300 to 2000 pixels, every number of tabs from 1 to 14, on screens of 100, 125 and 150 %.</summary>
public sealed class TabStripLayoutTests
{
    /// <summary>The "+" behind the tabs.</summary>
    private const double Behind = 28;

    /// <summary>Less than any screen can show; what two ways of reckoning may differ by.</summary>
    private const double Hair = 0.0001;

    public static TheoryData<double> Scales => [1, 1.25, 1.5];

    [Theory]
    [MemberData(nameof(Scales))]
    public void Tabs_are_as_wide_as_the_room_allows_between_72_and_200(double scale) => Check(scale, strip =>
    {
        var width = strip.Layout.TabWidth;
        var pixel = 1 / scale;
        return width is >= 72 and <= 200
            && (width == 200 || (width + pixel) * strip.Count > strip.Room - Behind - Hair)
            && (width == 72 || width * strip.Count <= strip.Room - Behind + Hair);
    });

    [Theory]
    [MemberData(nameof(Scales))]
    public void What_stands_behind_the_tabs_follows_the_last_one_and_is_never_pushed_out(double scale) => Check(scale, strip =>
    {
        var (layout, count) = (strip.Layout, strip.Count);
        var end = layout.Within(double.MaxValue);
        return Near(layout.Place(count - 1, end).Right, layout.View)
            && layout.View + Behind <= strip.Room + Hair
            && (layout.TabWidth == 72 || Near(layout.View, count * layout.TabWidth));
    });

    /// <summary>However far it is scrolled and whichever one is chosen: no gap, nothing on top of each other, no edge between two pixels, and the chosen one whole.</summary>
    [Theory]
    [MemberData(nameof(Scales))]
    public void Tabs_stand_side_by_side_and_the_chosen_one_is_always_seen_whole(double scale) => CheckScrolled(scale, (strip, chosen, offset) =>
    {
        var (layout, count) = (strip.Layout, strip.Count);
        var edge = 0.0;
        for (var tab = 0; tab < count; tab++)
        {
            var (left, right) = layout.Place(tab, offset);
            if (!Near(left, edge) || right < left || right - left > layout.TabWidth + Hair || !Near(Math.Round(right * scale), right * scale))
            {
                return false;
            }

            edge = right;
        }

        var (from, to) = chosen < 0 ? (0, layout.TabWidth) : layout.Place(chosen, offset);
        return Near(edge, layout.View) && Near(to - from, layout.TabWidth);
    });

    /// <summary>The chosen one in its own place among its neighbours, not held at the edge.</summary>
    [Theory]
    [MemberData(nameof(Scales))]
    public void A_tab_that_is_asked_for_is_seen_whole_and_the_strip_moves_only_when_it_must(double scale) => CheckScrolled(scale, (strip, chosen, offset) =>
    {
        for (var tab = 0; tab < strip.Count; tab++)
        {
            var moved = strip.Layout.Showing(tab, offset);
            if (!IsWhole(tab, moved) || (IsWhole(tab, offset) && Math.Abs(moved - offset) >= 1 / scale))
            {
                return false;
            }
        }

        return true;

        bool IsWhole(int tab, double at)
        {
            var (left, right) = strip.Layout.Place(tab, at);
            return Near(right - left, strip.Layout.TabWidth) && Math.Abs(left - ((tab * strip.Layout.TabWidth) - at)) < (1 / scale) - Hair;
        }
    });

    /// <summary>A whole tab does not count as cut because of the last digit of a division.</summary>
    [Theory]
    [MemberData(nameof(Scales))]
    public void A_tab_is_cut_when_a_pixel_of_it_is_missing_and_not_before(double scale) => Check(scale, strip => Enumerable.Range(0, strip.Count).All(tab =>
    {
        var (left, right) = strip.Layout.Place(tab, 0);
        return strip.Layout.IsCut(right - left) == (strip.Layout.TabWidth - (right - left) > 0.5 / scale);
    }));

    /// <summary>A strip between the rail and the person's name in the smallest usual window.</summary>
    [Fact]
    public void Twelve_tabs_fit_into_a_window_of_1366() => Assert.InRange(new TabStripLayout(1366 - 64 - 170, Behind, 12, 0, 1).TabWidth, 90, 100);

    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    [InlineData(99)]
    public void A_strip_without_room_for_one_tab_breaks_nothing(double room)
    {
        var layout = new TabStripLayout(room, Behind, 3, 1, 1);

        Assert.Equal(Math.Max(room - Behind, 0), layout.View);
        Assert.Equal((0, layout.View), layout.Place(1, layout.Showing(1, 0)));
    }

    [Fact]
    public void A_strip_without_tabs_has_what_stands_behind_them_at_its_beginning() => Assert.Equal(0, new TabStripLayout(1000, Behind, 0, -1, 1).View);

    private sealed record Strip(double Room, int Count, int Chosen, TabStripLayout Layout);

    private static void Check(double scale, Func<Strip, bool> holds) => Assert.Null(Strips(scale, _ => [-1]).FirstOrDefault(strip => !holds(strip)));

    /// <summary>Every strip that is too narrow for its tabs, with every tab chosen and with none, at the beginning, at the end and between.</summary>
    private static void CheckScrolled(double scale, Func<Strip, int, double, bool> holds)
    {
        var strips = Strips(scale, count => Enumerable.Range(-1, count + 1)).Where(strip => strip.Layout.View + Hair < strip.Count * strip.Layout.TabWidth);
        var faults =
            from strip in strips
            let end = strip.Layout.Within(double.MaxValue)
            from offset in new[] { 0, end / 7, end / 2, end - 1, end }
            let within = strip.Layout.Within(offset)
            where !holds(strip, strip.Chosen, within)
            select (strip.Room, strip.Count, strip.Chosen, within);

        Assert.Empty(faults.Take(3));
    }

    private static IEnumerable<Strip> Strips(double scale, Func<int, IEnumerable<int>> chosen) =>
        from pixels in Enumerable.Range(300, 1701)
        let room = pixels / scale
        from count in Enumerable.Range(1, 14)
        from one in chosen(count)
        select new Strip(room, count, one, new TabStripLayout(room, Behind, count, one, scale));

    private static bool Near(double one, double other) => Math.Abs(one - other) < Hair;
}
