using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Otomasyon.Desktop.Look;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>The theme as the program merges it, and elements that stand in it without a window. Only to be used on the LookThread, which its brushes belong to.</summary>
internal static class Themed
{
    public static ResourceDictionary Theme { get; } = (ResourceDictionary)Application.LoadComponent(new Uri("/Otomasyon.Desktop;component/Look/Theme.xaml", UriKind.Relative));

    public static Brush Brush(string name) => (Brush)Theme[name];

    public static Color Colour(string name) => ((SolidColorBrush)Brush(name)).Color;

    /// <summary>The element as large as it wants to be, its styles and templates in place.</summary>
    /// <returns>What it stands in now.</returns>
    public static Grid Show(params UIElement[] elements)
    {
        var ground = new Grid { Resources = Theme };
        foreach (var element in elements)
        {
            ground.Children.Add(element);
        }

        ground.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Arrange(ground, ground.DesiredSize);
        return ground;
    }

    /// <summary>Lays an element without a parent out as on a screen of that scale.</summary>
    public static void Lay(FrameworkElement element, Size size, double scale = 1) => Lay(element, () => Arrange(element, size), scale);

    /// <summary>What a window shows, as large as it wants to be. The window itself is not opened: it would stand on the screen of whoever works there.</summary>
    public static FrameworkElement Inside(Window window, double scale = 1)
    {
        window.Resources = Theme;
        window.ApplyTemplate();
        var inside = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        Lay(window, () => SizeToContent(window, inside), scale);
        return inside;
    }

    /// <summary>As a window does it: it asks once how much its content wants, and does not ask again when it has given it that.</summary>
    public static void SizeToContent(Window window, FrameworkElement inside)
    {
        inside.Measure(new Size(window.MaxWidth, double.PositiveInfinity));
        inside.Arrange(new Rect(0, 0, Math.Max(inside.DesiredSize.Width, window.MinWidth), inside.DesiredSize.Height));
        inside.UpdateLayout();
    }

    /// <summary>
    /// The parts of an element that stand in less room than they want. What scrolls cuts off what does not fit, as it should. A part that keeps to its own edge has a
    /// clip also where it has all its room: that one is as large as the part.
    /// </summary>
    public static List<string> CutOff(FrameworkElement element) =>
    [
        .. Parts<FrameworkElement>(element)
            .Where(part => part is not ScrollContentPresenter && LayoutInformation.GetLayoutClip(part) is { } clip && !clip.Bounds.Contains(new Rect(part.RenderSize)))
            .Select(part => $"{part.GetType().Name} {part.Name}"),
    ];

    /// <summary>The first element of a kind below another one, and of a name if one is given.</summary>
    public static T Part<T>(DependencyObject above, string? name = null)
        where T : FrameworkElement => Parts<T>(above).First(part => name is null || part.Name == name);

    public static IEnumerable<T> Parts<T>(DependencyObject above)
        where T : FrameworkElement
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(above); index++)
        {
            var child = VisualTreeHelper.GetChild(above, index);
            if (child is T part)
            {
                yield return part;
            }

            foreach (var below in Parts<T>(child))
            {
                yield return below;
            }
        }
    }

    private static void Lay(FrameworkElement root, Action arrange, double scale)
    {
        // Outside a window WPF gives a scale only to the parts that are there already, so they are made first.
        arrange();
        VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
        foreach (var part in Parts<FrameworkElement>(root).Prepend(root))
        {
            part.InvalidateMeasure();
            part.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        }

        arrange();
    }

    private static void Arrange(FrameworkElement element, Size size)
    {
        element.Measure(size);
        element.Arrange(new Rect(size));
        element.UpdateLayout();
    }
}