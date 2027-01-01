using System.Collections.Concurrent;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Xml.Linq;

namespace Otomasyon.Desktop.Look;

/// <summary>One shape of an icon on the field of 24 by 24. The second tone of a two-tone icon lets only a part of the colour through.</summary>
public sealed record IconShape(Geometry Outline, double Opacity);

/// <summary>
/// Reads the icon texts of MudBlazor, which are pieces of SVG written for a browser. It knows what stands in the filled and the two-tone icons and
/// refuses everything else: a part that is left out in silence is a hole in the screen nobody can explain.
/// </summary>
public static class IconText
{
    /// <summary>Every icon is drawn on a square field of this size.</summary>
    public const double Field = 24;

    private static readonly ConcurrentDictionary<string, IReadOnlyList<IconShape>> Known = new(StringComparer.Ordinal);

    /// <summary>The shapes of an icon in the order they are drawn, read once for every text. They are frozen, so any thread may have them.</summary>
    /// <exception cref="FormatException">The text has an element, an attribute or a colour that is not known here.</exception>
    public static IReadOnlyList<IconShape> Read(string icon) =>
        Known.GetOrAdd(icon, static text => [.. Shapes(XElement.Parse($"<g>{text}</g>"), new Manner(Filled: true, FillRule.Nonzero, Opacity: 1, Matrix.Identity))]);

    private static IEnumerable<IconShape> Shapes(XElement element, Manner outer)
    {
        if ((string?)element.Attribute("display") == "none")
        {
            return [];
        }

        var manner = element.Attributes().Aggregate(outer, (sofar, attribute) => sofar.With(attribute));
        if (element.Name.LocalName == "g")
        {
            return element.Elements().SelectMany(child => Shapes(child, manner));
        }

        var outline = Outline(element, manner.Rule);
        return manner.Filled && !outline.IsEmpty() ? [new IconShape(Placed(outline, manner.Place), manner.Opacity)] : [];
    }

    private static Geometry Outline(XElement element, FillRule rule)
    {
        double Number(string name) => (string?)element.Attribute(name) is { } text ? Parse(text) : 0;
        string Text(string name) => (string?)element.Attribute(name) ?? throw new FormatException($"An icon has a <{element.Name.LocalName}> without '{name}'.");

        return element.Name.LocalName switch
        {
            "path" => Geometry.Parse((rule == FillRule.Nonzero ? "F1 " : "F0 ") + Text("d")),
            "rect" => new RectangleGeometry(new Rect(Number("x"), Number("y"), Number("width"), Number("height"))),
            "circle" => new EllipseGeometry(new Point(Number("cx"), Number("cy")), Number("r"), Number("r")),
            "ellipse" => new EllipseGeometry(new Point(Number("cx"), Number("cy")), Number("rx"), Number("ry")),
            "polygon" or "polyline" => Polygon(PointCollection.Parse(Text("points")), rule),
            // It has no area, and nobody here draws the line around a shape.
            "line" => Geometry.Empty,
            var name => throw new FormatException($"An icon has a <{name}>, which is not read here."),
        };
    }

    private static StreamGeometry Polygon(PointCollection corners, FillRule rule)
    {
        var polygon = new StreamGeometry { FillRule = rule };
        using (var pen = polygon.Open())
        {
            pen.BeginFigure(corners[0], isFilled: true, isClosed: true);
            pen.PolyLineTo([.. corners.Skip(1)], isStroked: true, isSmoothJoin: false);
        }

        return polygon;
    }

    private static Geometry Placed(Geometry outline, Matrix place)
    {
        if (!place.IsIdentity)
        {
            // A path comes frozen out of the parser.
            outline = outline.Clone();
            outline.Transform = new MatrixTransform(place);
        }

        outline.Freeze();
        return outline;
    }

    private static double Parse(string number) => double.Parse(number, CultureInfo.InvariantCulture);

    /// <summary>How a shape is drawn. An element hands it to the ones inside it.</summary>
    private readonly record struct Manner(bool Filled, FillRule Rule, double Opacity, Matrix Place)
    {
        public Manner With(XAttribute attribute) => attribute.Name.LocalName switch
        {
            "fill" when attribute.Value == "none" => this with { Filled = false },
            "style" when attribute.Value == "fill:none" => this with { Filled = false },
            "fill-rule" => this with { Rule = attribute.Value == "evenodd" ? FillRule.EvenOdd : FillRule.Nonzero },
            // Two shapes one above the other in a half-transparent group would be too dark where they meet; no icon has that.
            "opacity" or "fill-opacity" => this with { Opacity = Opacity * Parse(attribute.Value) },
            "transform" => this with { Place = MatrixOf(attribute.Value) * Place },
            "d" or "points" or "x" or "y" or "width" or "height" or "cx" or "cy" or "r" or "x1" or "x2" or "y1" or "y2" => this,
            // On a rectangle they would be round corners.
            "rx" or "ry" when attribute.Parent?.Name.LocalName == "ellipse" => this,
            // Nothing in a still picture of one colour that nobody cuts off.
            "display" or "enable-background" or "class" or "clip-rule" => this,
            _ => throw new FormatException($"An icon has {attribute}, which is not read here."),
        };

        private static Matrix MatrixOf(string transform)
        {
            const string kind = "matrix(";
            if (!transform.StartsWith(kind, StringComparison.Ordinal) || !transform.EndsWith(')'))
            {
                throw new FormatException($"An icon has the transform '{transform}', which is not read here.");
            }

            double[] m = [.. transform[kind.Length..^1].Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Select(Parse)];
            return new Matrix(m[0], m[1], m[2], m[3], m[4], m[5]);
        }
    }
}
