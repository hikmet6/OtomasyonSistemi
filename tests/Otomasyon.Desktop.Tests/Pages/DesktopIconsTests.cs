using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Web.Ui.Navigation;

namespace Otomasyon.Desktop.Tests.Pages;

/// <summary>A screen is found by its icon, so a new one may not come without, nor with that of its neighbour.</summary>
public sealed class DesktopIconsTests
{
    [Fact]
    public void Every_screen_has_an_icon_and_none_is_left_from_a_screen_that_is_gone()
    {
        var screens = ScreenCatalog.All.Select(entry => entry.Key).ToList();

        Assert.Equal([], screens.Except(DesktopIcons.ByScreen.Keys));
        Assert.Equal([], DesktopIcons.ByScreen.Keys.Except(screens));
    }

    [Fact]
    public void No_two_screens_of_a_group_have_the_same()
    {
        var shared = ScreenCatalog.All.GroupBy(entry => (entry.Group, Icon: DesktopIcons.For(entry))).Where(screens => screens.Count() > 1);

        Assert.Equal([], shared.Select(screens => string.Join(" = ", screens.Select(entry => entry.Key))));
    }

    /// <summary>Some icons of the two-tone set have one tone only; beside the others they look like a mistake.</summary>
    [Fact]
    public void Every_icon_has_its_second_tone() =>
        Assert.Equal([], DesktopIcons.ByScreen.Where(icon => !icon.Value.Contains("opacity=\".3\"", StringComparison.Ordinal)).Select(icon => icon.Key));

    /// <summary>A tab with a file stands in the same row.</summary>
    [Fact]
    public void A_file_has_two_tones_too_and_is_taken_for_no_screen()
    {
        Assert.Contains("opacity=\".3\"", TabLabel.DocumentIcon, StringComparison.Ordinal);
        Assert.DoesNotContain(TabLabel.DocumentIcon, DesktopIcons.ByScreen.Values);
    }

    [Fact]
    public void A_screen_without_one_still_has_the_webs()
    {
        var unknown = ScreenCatalog.All[0] with { Key = "yeni-ekran" };

        Assert.Equal(unknown.Icon, DesktopIcons.For(unknown));
    }
}
