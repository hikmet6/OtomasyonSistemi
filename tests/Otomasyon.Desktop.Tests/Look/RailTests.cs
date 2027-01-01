using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Otomasyon.Desktop.Look;
using Icons = MudBlazor.Icons;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>The buttons of the rail and the number on them.</summary>
public sealed class RailTests
{
    public static MatrixTheoryData<string, double> WordsAndScales => new(["Menü", "Bildirimler", "Görevler"], [1, 1.25, 1.5, 1.75, 2]);

    [Theory]
    [InlineData(null, null)]
    [InlineData(-1, null)]
    [InlineData(0, null)]
    [InlineData(1, "1")]
    [InlineData(99, "99")]
    [InlineData(100, "99+")]
    [InlineData(12345, "99+")]
    public async Task A_badge_says_how_many_and_is_not_there_for_none(int? count, string? expected)
    {
        var (text, seen) = await LookThread.RunAsync(() =>
        {
            var badge = new Badge { Count = count };
            Themed.Show(badge);
            return (badge.Text, badge.IsVisible || badge.Visibility == Visibility.Visible);
        });

        Assert.Equal(expected, text);
        Assert.Equal(expected is not null, seen);
    }

    [Theory]
    [MemberData(nameof(WordsAndScales))]
    public async Task The_word_and_the_longest_number_are_not_cut(string word, double scale)
    {
        var cut = await LookThread.RunAsync(() =>
        {
            var button = new RailButton { Content = word, Icon = Icons.Material.Filled.Notifications, Count = 100 };
            var stage = new ContentControl { Resources = Themed.Theme, Style = (Style)Themed.Theme["Ground"], Content = button };
            Themed.Lay(stage, new Size(64, 56), scale);
            return Themed.Parts<FrameworkElement>(button).Where(part => LayoutInformation.GetLayoutClip(part) is not null).Select(part => part.GetType().Name).ToList();
        });

        Assert.Empty(cut);
    }

    [Theory]
    [InlineData(null, "Bildirimler")]
    [InlineData(0, "Bildirimler")]
    [InlineData(12, "Bildirimler, 12")]
    [InlineData(140, "Bildirimler, 140")]
    public async Task A_screen_reader_says_the_number_with_the_word(int? count, string expected)
    {
        var name = await LookThread.RunAsync(() => PeerOf(new RailButton { Content = "Bildirimler", Count = count }).GetName());

        Assert.Equal(expected, name);
    }

    [Fact]
    public async Task Only_a_button_with_a_panel_says_whether_it_is_open()
    {
        var (without, closed, open) = await LookThread.RunAsync(() => (StateOf(null), StateOf(false), StateOf(true)));

        Assert.Null(without);
        Assert.Equal(ExpandCollapseState.Collapsed, closed);
        Assert.Equal(ExpandCollapseState.Expanded, open);

        static ExpandCollapseState? StateOf(bool? open) => Panel(new RailButton { Content = "Menü", PanelOpen = open })?.ExpandCollapseState;
    }

    /// <summary>A screen reader opens and closes the panel through the button's click, as the mouse does, and does not open an open one again.</summary>
    [Theory]
    [InlineData(false, 1, 0)]
    [InlineData(true, 0, 1)]
    public async Task Opening_and_closing_is_a_click_where_it_changes_something(bool open, int clicksToOpen, int clicksToClose)
    {
        var (opening, closing) = await LookThread.RunAsync(() =>
        {
            var clicks = 0;
            var button = new RailButton { Content = "Menü", PanelOpen = open };
            button.Click += (_, _) => clicks++;

            // The press of a peer is carried out a moment later, like a real one.
            var panel = Panel(button)!;
            panel.Expand();
            LookThread.DoEvents();
            var first = clicks;
            panel.Collapse();
            LookThread.DoEvents();
            return (first, clicks - first);
        });

        Assert.Equal((clicksToOpen, clicksToClose), (opening, closing));
    }

    private static AutomationPeer PeerOf(RailButton button)
    {
        Themed.Show(button);
        return UIElementAutomationPeer.CreatePeerForElement(button);
    }

    private static IExpandCollapseProvider? Panel(RailButton button) => (IExpandCollapseProvider?)PeerOf(button).GetPattern(PatternInterface.ExpandCollapse);
}
