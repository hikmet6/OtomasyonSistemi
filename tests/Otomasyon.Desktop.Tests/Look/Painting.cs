using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Otomasyon.Desktop.Look;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>
/// Everything that can be seen in an element as it stands there now, read from its brushes in the order in which WPF paints them: what was painted
/// last at a place is the ground of what comes next there.
/// </summary>
internal sealed class Painting
{
    private readonly Visual _root;
    private readonly List<Area> _areas;
    private readonly List<Ink> _inks = [];

    private Painting(Visual root, Color ground) => (_root, _areas) = (root, [new Area(new Rect(-1e6, -1e6, 2e6, 2e6), ground)]);

    public static List<Ink> Of(Visual element, Color ground)
    {
        var painting = new Painting(element, ground);
        painting.Add(element);

        // An area with nothing on it is a sign itself: the bar at the chosen row, the handle of a scroll bar, how far something has come.
        return [.. painting._inks, .. painting._areas.Where(area => area is { Sign: not null, IsGround: false }).Select(area => area.Sign!)];
    }

    private void Add(DependencyObject element)
    {
        if (element is UIElement { Visibility: not Visibility.Visible })
        {
            return;
        }

        switch (element)
        {
            case Border border:
                // One in the colour of the ground is a gap, not an edge: around the number on an icon.
                if (border.BorderThickness != default && Solid(border.BorderBrush) is { } edge && edge != Behind(border).Colour)
                {
                    Draw(border, "edge", edge, isText: false);
                }

                Paint(border, border.Background, border.Child is null);
                break;
            case Panel panel:
                Paint(panel, panel.Background, canBeSign: false);
                break;
            case MaterialIcon icon:
                Draw(icon, "icon", Solid(icon.Foreground)!.Value, isText: false);
                break;
            default:
                // The letters one types are drawn by an element WPF does not show to others.
                if (element is TextBlock || element.GetType().Name == "TextBoxView")
                {
                    Draw((FrameworkElement)element, "text", Solid(TextElement.GetForeground(element))!.Value, isText: true);
                }

                break;
        }

        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
        {
            Add(VisualTreeHelper.GetChild(element, index));
        }
    }

    private void Draw(FrameworkElement element, string what, Color colour, bool isText)
    {
        var ground = Behind(element);
        ground.IsGround = true;
        _inks.Add(new Ink(Name(element, what), colour, ground.Colour, isText));
    }

    private void Paint(FrameworkElement element, Brush? brush, bool canBeSign)
    {
        if (Solid(brush) is { } colour)
        {
            var behind = Behind(element);
            behind.IsGround = true;
            _areas.Add(new Area(Place(element), colour) { Sign = canBeSign ? new Ink(Name(element, "sign"), colour, behind.Colour, IsText: false) : null });
        }
    }

    private Area Behind(FrameworkElement element)
    {
        var place = Place(element);
        return _areas.Last(area => area.Place.Contains(place));
    }

    /// <summary>A hair smaller than it is, so that what fills its place exactly is found in it.</summary>
    private Rect Place(FrameworkElement element)
    {
        var place = element.TransformToAncestor(_root).TransformBounds(new Rect(element.RenderSize));
        place.Inflate(place.Width > 1 ? -0.1 : 0, place.Height > 1 ? -0.1 : 0);
        return place;
    }

    private static string Name(FrameworkElement element, string what) => element.Name.Length == 0 ? what : $"{what} ({element.Name})";

    private static Color? Solid(Brush? brush) => brush is SolidColorBrush { Color: { A: 255 } colour } ? colour : null;

    private sealed record Area(Rect Place, Color Colour)
    {
        public Ink? Sign { get; init; }

        public bool IsGround { get; set; }
    }
}
