namespace Otomasyon.Desktop.Look;

/// <summary>
/// Where the tabs of a strip stand. All are equally wide: 200 units while there is room, then narrower down to 72. Below that the strip scrolls, and
/// the chosen tab stays at the edge it would have gone over, in front of the others. Everything lies on whole pixels of the screen: an edge between
/// two of them is a blurred line.
/// </summary>
public sealed class TabStripLayout
{
    private const double Widest = 200;
    private const double Narrowest = 72;

    private readonly int _count;
    private readonly int _chosen;
    private readonly double _scale;

    /// <param name="room">How wide the strip is.</param>
    /// <param name="behind">How much of it what stands behind the tabs takes.</param>
    /// <param name="chosen">The place of the chosen tab, or -1 when none is.</param>
    /// <param name="scale">Pixels in a unit: 1.25 on a screen of 125 %.</param>
    public TabStripLayout(double room, double behind, int count, int chosen, double scale)
    {
        (_count, _chosen, _scale) = (count, chosen, scale);
        var free = Math.Max(OnPixel(room - behind), 0);
        TabWidth = Math.Clamp(OnPixel(free / Math.Max(count, 1)), OnPixel(Narrowest), OnPixel(Widest));
        View = Math.Min(count * TabWidth, free);
    }

    public double TabWidth { get; }

    /// <summary>How much of the strip the tabs take, from its left edge on. What stands behind them begins here.</summary>
    public double View { get; }

    /// <summary>The offset nearest to the wanted one that does not scroll past the first or the last tab.</summary>
    public double Within(double offset) => Math.Clamp(offset, 0, (_count * TabWidth) - View);

    /// <summary>The offset nearest to the present one with which a tab is seen whole, beside the chosen one and not behind it.</summary>
    public double Showing(int tab, double offset)
    {
        var first = tab > _chosen && _chosen >= 0 ? tab - 1 : tab;
        var last = tab < _chosen ? tab + 1 : tab;
        return Within(Math.Min(first * TabWidth, Math.Max(((last + 1) * TabWidth) - View, offset)));
    }

    /// <summary>The part of a tab that is seen; its left and its right edge are the same when nothing is.</summary>
    public (double Left, double Right) Place(int tab, double offset)
    {
        var (from, to) = (0.0, View);
        if (_chosen >= 0)
        {
            var left = Math.Clamp(At(_chosen), 0, Math.Max(View - TabWidth, 0));
            var right = Math.Min(left + TabWidth, View);
            if (tab == _chosen)
            {
                return (left, right);
            }

            (from, to) = tab < _chosen ? (0, left) : (right, View);
        }

        return (Math.Clamp(At(tab), from, to), Math.Clamp(At(tab) + TabWidth, from, to));

        double At(int place) => OnPixel((place * TabWidth) - offset);
    }

    /// <summary>Whether that is less than a whole tab. Two edges on whole pixels are a hair nearer or farther than they should be, by the division by the scale.</summary>
    public bool IsCut(double width) => OnPixel(width) < OnPixel(TabWidth);

    /// <summary>The next lower whole pixel. What was a whole pixel already may come a hair below it out of a division by the scale.</summary>
    private double OnPixel(double units) => Math.Floor((units * _scale) + 0.001) / _scale;
}
