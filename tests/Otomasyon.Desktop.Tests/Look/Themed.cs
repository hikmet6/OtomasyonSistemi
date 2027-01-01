using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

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
        ground.Arrange(new Rect(ground.DesiredSize));
        ground.UpdateLayout();
        return ground;
    }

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
}
