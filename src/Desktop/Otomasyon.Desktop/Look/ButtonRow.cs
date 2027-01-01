using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Otomasyon.Desktop.Look;

/// <summary>
/// The buttons at the end of a card or of a small window: at the right, in the order they are given in. Those there is no room for stand in a row of
/// their own below, since a word cut off on a button leaves nobody the choice.
/// </summary>
public sealed class ButtonRow : Panel
{
    private const double Gap = 8;

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement button in InternalChildren)
        {
            button.Measure(availableSize);
        }

        var rows = Rows(availableSize.Width);
        return new Size(rows.Select(WidthOf).DefaultIfEmpty().Max(), rows.Sum(HeightOf) + (Math.Max(rows.Count - 1, 0) * Gap));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var top = 0.0;
        foreach (var row in Rows(finalSize.Width))
        {
            var left = finalSize.Width - WidthOf(row);
            foreach (var button in row)
            {
                button.Arrange(new Rect(new Point(left, top), button.DesiredSize));
                left += button.DesiredSize.Width + Gap;
            }

            top += HeightOf(row) + Gap;
        }

        return finalSize;
    }

    private static double WidthOf(List<UIElement> row) => row.Sum(button => button.DesiredSize.Width) + ((row.Count - 1) * Gap);

    private static double HeightOf(List<UIElement> row) => row.Max(button => button.DesiredSize.Height);

    private List<List<UIElement>> Rows(double width)
    {
        // What a part wants WPF puts onto whole pixels: what comes back may be less by up to half a pixel. To break a row for that would put its last
        // button below the edge of the window that was made for it.
        var room = width + (0.5 / VisualTreeHelper.GetDpi(this).DpiScaleX);
        List<List<UIElement>> rows = [];
        foreach (var button in InternalChildren.Cast<UIElement>().Where(button => button.Visibility != Visibility.Collapsed))
        {
            if (rows.LastOrDefault() is { } row && WidthOf([.. row, button]) <= room)
            {
                row.Add(button);
            }
            else
            {
                rows.Add([button]);
            }
        }

        return rows;
    }
}
