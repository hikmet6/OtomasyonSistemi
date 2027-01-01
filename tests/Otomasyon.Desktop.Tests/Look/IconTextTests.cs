using System.Windows;
using System.Windows.Media;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Desktop.Look;
using Otomasyon.Web.Ui.Navigation;
using Icons = MudBlazor.Icons;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>The icon texts of MudBlazor, which change with the package, and what the reader does with one it does not know.</summary>
public sealed class IconTextTests
{
    [Fact]
    public void Every_icon_of_the_menu_can_be_drawn()
    {
        string[] icons = [.. ScreenCatalog.All.Select(DesktopIcons.For), .. Enum.GetValues<ScreenGroup>().Select(ScreenCatalog.GroupIcon)];

        Assert.All(icons, AssertDrawn);
    }

    /// <summary>All of them, a few thousand: an icon chosen tomorrow is then known to work. The one left out has a clip path, which is not read.</summary>
    [Theory]
    [InlineData(typeof(Icons.Material.Filled))]
    [InlineData(typeof(Icons.Material.TwoTone), nameof(Icons.Material.TwoTone.MedicationLiquid))]
    public void Every_icon_of_the_package_can_be_drawn(Type icons, params string[] refused)
    {
        var texts = icons.GetFields().ToDictionary(field => field.Name, field => (string)field.GetRawConstantValue()!);

        Assert.True(texts.Count > 2000);
        Assert.All(texts.Where(icon => !refused.Contains(icon.Key)), icon => AssertDrawn(icon.Value));
        Assert.All(refused, name => Assert.Throws<FormatException>(() => IconText.Read(texts[name])));
    }

    [Theory]
    [InlineData("""<text x="2" y="20">A</text>""")]
    [InlineData("""<path d="M4 4h16v16H4z" fill="#ff0000"/>""")]
    [InlineData("""<path d="M4 4h16v16H4z" stroke="black"/>""")]
    [InlineData("""<path d="M4 4h16v16H4z" style="opacity:.3"/>""")]
    [InlineData("""<rect width="16" height="16" rx="2"/>""")]
    [InlineData("""<rect width="16" height="16" transform="rotate(45)"/>""")]
    [InlineData("""<path fill="none"/>""")]
    public void What_it_does_not_know_is_refused(string icon) => Assert.Throws<FormatException>(() => IconText.Read(icon));

    [Fact]
    public void A_text_is_read_once() => Assert.Same(IconText.Read(Icons.Material.Filled.Search), IconText.Read(new string(Icons.Material.Filled.Search)));

    [Fact]
    public void The_second_tone_lets_a_part_of_the_colour_through() =>
        Assert.Equal([0.3, 1], IconText.Read(Icons.Material.TwoTone.Inventory2).Select(shape => shape.Opacity).Distinct().Order());

    /// <summary>A browser fills what two turns of a path enclose; only <c>evenodd</c> leaves a hole there.</summary>
    [Theory]
    [InlineData("", 64)]
    [InlineData("""fill-rule="evenodd" """, 48)]
    public void A_shape_inside_a_shape_is_a_hole_only_when_the_icon_says_so(string rule, double area)
    {
        var shape = Assert.Single(IconText.Read($"""<path {rule}d="M0 0h8v8H0z M2 2h4v4H2z"/>"""));

        Assert.Equal(area, shape.Outline.GetArea(), 3);
    }

    /// <summary>A group hands on what it says: here "draw nothing", the half-transparent tone and the place of a turned rectangle.</summary>
    [Fact]
    public void What_a_group_says_counts_for_what_is_in_it()
    {
        Assert.Empty(IconText.Read("""<g fill="none"><path d="M0 0h24v24H0z"/></g>"""));
        Assert.Empty(IconText.Read("""<g display="none"><g display="inline"><path d="M0 0h24v24H0z"/></g></g>"""));
        Assert.Equal(0.15, Assert.Single(IconText.Read("""<g opacity=".3"><circle cx="12" cy="12" r="2" opacity=".5"/></g>""")).Opacity, 9);
        Assert.Equal(new Rect(10, 20, 2, 4), Assert.Single(IconText.Read("""<g transform="matrix(2 0 0 2 10 20)"><rect width="1" height="2"/></g>""")).Outline.Bounds);
    }

    private static void AssertDrawn(string icon)
    {
        var shapes = IconText.Read(icon);
        var bounds = shapes.Aggregate(Rect.Empty, (sofar, shape) => Rect.Union(sofar, shape.Outline.Bounds));

        Assert.True(shapes.Sum(shape => shape.Outline.GetArea()) > 5, $"Nothing to see: {icon}");
        Assert.True(new Rect(-0.3, -0.3, IconText.Field + 0.6, IconText.Field + 0.6).Contains(bounds), $"Outside its field: {icon}");
    }
}
