using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Otomasyon.Desktop.Look;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>Something written or drawn, and what is behind it.</summary>
internal sealed record Ink(string Where, Color Colour, Color Ground, bool IsText)
{
    /// <summary>As the accessibility rules of the web (WCAG 2) count it: 1 is the same colour, 21 is black on white.</summary>
    public double Contrast
    {
        get
        {
            var (one, other) = (Luminance(Colour), Luminance(Ground));
            return (Math.Max(one, other) + 0.05) / (Math.Min(one, other) + 0.05);
        }
    }

    /// <summary>Everything that can be seen in an element as it stands there now, read from its brushes.</summary>
    public static List<Ink> In(DependencyObject element, Color ground)
    {
        var found = new List<Ink>();
        Collect(element, ground, found);
        return found;
    }

    private static void Collect(DependencyObject element, Color ground, List<Ink> found)
    {
        if (element is UIElement { Visibility: not Visibility.Visible })
        {
            return;
        }

        switch (element)
        {
            case Border border:
                // One in the colour of the ground is a gap, not an edge: around the number on an icon.
                if (border.BorderThickness != default && Solid(border.BorderBrush) is { } edge && edge != ground)
                {
                    found.Add(new Ink(Name(border, "edge"), edge, ground, IsText: false));
                }

                if (Solid(border.Background) is { } own)
                {
                    // With nothing in it and smaller than its place, it is a sign itself: the bar at the chosen row, the handle of a scroll bar.
                    if (border.Child is null && !IsLayer(border))
                    {
                        found.Add(new Ink(Name(border, "sign"), own, ground, IsText: false));
                    }

                    ground = own;
                }

                break;
            case Panel panel:
                ground = Solid(panel.Background) ?? ground;
                break;
            case MaterialIcon icon:
                found.Add(new Ink(Name(icon, "icon"), Solid(icon.Foreground)!.Value, ground, IsText: false));
                break;
            default:
                // The letters one types are drawn by an element WPF does not show to others.
                if (element is TextBlock || element.GetType().Name == "TextBoxView")
                {
                    found.Add(new Ink(Name((FrameworkElement)element, "text"), Solid(TextElement.GetForeground(element))!.Value, ground, IsText: true));
                }

                break;
        }

        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
        {
            var child = VisualTreeHelper.GetChild(element, index);
            Collect(child, ground, found);

            // What follows it in the same place is drawn over it.
            if (child is Border { Visibility: Visibility.Visible } layer && IsLayer(layer))
            {
                ground = Solid(layer.Background) ?? ground;
            }
        }
    }

    /// <summary>Whether it lies behind its neighbours and fills the place they share, as the frame of a text box does.</summary>
    private static bool IsLayer(Border border) =>
        border.Child is null && VisualTreeHelper.GetParent(border) is Grid place && border.RenderSize == place.RenderSize;

    private static string Name(FrameworkElement element, string what) => element.Name.Length == 0 ? what : $"{what} ({element.Name})";

    private static Color? Solid(Brush? brush) => brush is SolidColorBrush { Color: { A: 255 } colour } ? colour : null;

    private static double Luminance(Color colour) => (0.2126 * Linear(colour.R)) + (0.7152 * Linear(colour.G)) + (0.0722 * Linear(colour.B));

    private static double Linear(byte part)
    {
        var share = part / 255.0;
        return share <= 0.04045 ? share / 12.92 : Math.Pow((share + 0.055) / 1.055, 2.4);
    }
}
