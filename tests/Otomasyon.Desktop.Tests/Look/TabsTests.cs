using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Otomasyon.Desktop.Look;
using Icons = MudBlazor.Icons;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>The tabs as elements in their strip: what they show, where they stand, and what mouse, keyboard and screen reader do with them.</summary>
public sealed class TabsTests
{
    /// <summary>What happens to the tabs while somebody is looking for one among them. After each of them WPF measures the strip anew.</summary>
    private static readonly Dictionary<string, Action<TabStripPanel>> Happenings = new()
    {
        ["the mouse comes to a tab"] = strip => States.Put(Tab(strip, 13), State.UnderMouse),
        ["a page has another title"] = strip => Tab(strip, 13).Title = "Stok",
        ["a tab is closed"] = strip => strip.Children.RemoveAt(12),
        ["a tab is opened behind"] = strip => strip.Children.Insert(14, new TabHeader { Title = "Stok" }),
    };

    public static TheoryData<string> WhatHappens => [.. Happenings.Keys];

    public static MatrixTheoryData<State, double> GroundsAndScales => new([State.UnderMouse, State.Usual], [1, 1.25, 1.5, 1.75, 2]);

    [Theory]
    [InlineData(TabMark.None, "Stok Kartları")]
    [InlineData(TabMark.Starting, "Stok Kartları, açılıyor")]
    [InlineData(TabMark.Broken, "Stok Kartları, çalışmıyor")]
    public async Task The_tooltip_and_the_screen_reader_say_the_whole_name_and_what_the_mark_means(TabMark mark, string expected)
    {
        var (tooltip, name) = await LookThread.RunAsync(() =>
        {
            var tab = new TabHeader { Title = "Stok Kartları", Mark = mark };
            Themed.Show(tab);
            return (tab.ToolTip, PeerOf(tab).GetName());
        });

        Assert.Equal(expected, tooltip);
        Assert.Equal(expected, name);
    }

    [Theory]
    [InlineData(TabMark.None, Icons.Material.Filled.Inventory2)]
    [InlineData(TabMark.Starting, Icons.Material.Filled.HourglassEmpty)]
    [InlineData(TabMark.Broken, Icons.Material.Filled.Warning)]
    public async Task A_mark_stands_in_place_of_the_icon(TabMark mark, string expected)
    {
        var icon = await LookThread.RunAsync(() =>
        {
            var tab = new TabHeader { Title = "Stok Kartları", Icon = Icons.Material.Filled.Inventory2, Mark = mark };
            Themed.Show(tab);
            return Themed.Part<MaterialIcon>(tab, "Picture").Icon;
        });

        Assert.Equal(expected, icon);
    }

    [Fact]
    public async Task A_long_name_is_shortened_and_leaves_room_for_the_cross()
    {
        var (name, cross, width) = await LookThread.RunAsync(() =>
        {
            var strip = Strip(1, chosen: 0);
            Tab(strip, 0).Title = "Gelenler & Mal Kabul & Sayım & Transferler";
            Lay(strip, 228);
            var tab = Tab(strip, 0);
            return (Box(Themed.Part<TextBlock>(tab), tab), Box(Themed.Part<MaterialIcon>(Themed.Part<Button>(tab, "Cross")), tab), tab.ActualWidth);
        });

        Assert.Equal(200, width);
        Assert.True(name.Right <= cross.Left && cross.Right <= width, $"{name} {cross}");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2)]
    public async Task The_narrowest_tab_still_shows_the_widest_letter_and_the_dots(double scale)
    {
        var (room, needed) = await LookThread.RunAsync(() =>
        {
            var tab = new TabHeader { Title = "Muhafaza Değiştir", Icon = Icons.Material.Filled.Inventory, IsSelected = true, Width = 72 };
            var letters = new TextBlock { Text = "M…", HorizontalAlignment = HorizontalAlignment.Left };
            var stage = new ContentControl { Resources = Themed.Theme, Style = (Style)Themed.Theme["Ground"], Content = new StackPanel { Children = { tab, letters } } };
            Themed.Lay(stage, new Size(200, 100), scale);
            return (Themed.Part<TextBlock>(tab).ActualWidth, letters.ActualWidth);
        });

        Assert.True(needed <= room, $"{needed} in {room}");
    }

    [Theory]
    [InlineData(State.Usual, false, true, false)]
    [InlineData(State.UnderMouse, false, true, true)]
    [InlineData(State.Keyboard, false, true, true)]
    [InlineData(State.Usual, true, true, true)]
    [InlineData(State.UnderMouse, false, false, false)]
    [InlineData(State.Usual, true, false, false)]
    public async Task The_cross_is_there_for_the_mouse_for_the_keyboard_and_on_the_chosen_tab(State state, bool chosen, bool canClose, bool expected)
    {
        var seen = await LookThread.RunAsync(() =>
        {
            var tab = new TabHeader { Title = "Stok Kartları", IsSelected = chosen, CanClose = canClose };
            Themed.Show(tab);
            States.Put(tab, state);
            return Themed.Part<Button>(tab, "Cross").Visibility == Visibility.Visible;
        });

        Assert.Equal(expected, seen);
    }

    [Theory]
    [InlineData(State.UnderMouse, false)]
    [InlineData(State.Pressed, false)]
    [InlineData(State.Usual, true)]
    public async Task Its_icon_and_its_name_stay_where_they_are_when_it_is_pointed_at_or_chosen(State state, bool chosen)
    {
        var (before, after) = await LookThread.RunAsync(() => (Places(State.Usual, false), Places(state, chosen)));

        Assert.Equal(before, after);

        static (Point Icon, Point Name) Places(State state, bool chosen)
        {
            var tab = new TabHeader { Title = "Stok Kartları", Icon = Icons.Material.Filled.Inventory2, IsSelected = chosen };
            Themed.Show(tab);
            States.Put(tab, state);
            return (Box(Themed.Part<MaterialIcon>(tab, "Picture"), tab).TopLeft, Box(Themed.Part<TextBlock>(tab), tab).TopLeft);
        }
    }

    [Fact]
    public async Task The_cross_is_a_button_of_its_own_that_closes_this_tab_and_chooses_nothing()
    {
        var (name, type, ran) = await LookThread.RunAsync(() =>
        {
            var log = new List<string>();
            var tab = new TabHeader { Title = "Stok Kartları", IsSelected = true, CommandParameter = 7, Command = new Note(log, "choose"), CloseCommand = new Note(log, "close") };
            Themed.Show(tab);
            var cross = PeerOf(Themed.Part<Button>(tab, "Cross"));
            ((IInvokeProvider)cross.GetPattern(PatternInterface.Invoke)).Invoke();
            LookThread.DoEvents();
            return (cross.GetName(), cross.GetAutomationControlType(), log);
        });

        Assert.Equal("Sekmeyi kapat", name);
        Assert.Equal(AutomationControlType.Button, type);
        Assert.Equal(["close 7"], ran);
    }

    [Fact]
    public async Task A_screen_reader_finds_tabs_in_a_strip_and_chooses_one()
    {
        var (strip, tab, chosen, ran, alone) = await LookThread.RunAsync(() =>
        {
            var log = new List<string>();
            var panel = Strip(3, chosen: 1);
            Lay(panel, 1000);
            Tab(panel, 2).Command = new Note(log, "choose");
            Tab(panel, 2).CommandParameter = 2;
            var container = PeerOf(panel);
            var one = PeerOf(Tab(panel, 2));
            ((ISelectionItemProvider)one.GetPattern(PatternInterface.SelectionItem)).Select();
            LookThread.DoEvents();
            return (
                (container.GetName(), container.GetAutomationControlType()),
                (one.GetName(), one.GetAutomationControlType(), one.GetPattern(PatternInterface.Invoke)),
                container.GetChildren().Where(child => child.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider { IsSelected: true }).Select(child => child.GetName()).ToList(),
                log,
                ((ISelectionProvider)container.GetPattern(PatternInterface.Selection)).GetSelection().Length);
        });

        Assert.Equal(("Sekmeler", AutomationControlType.Tab), strip);
        Assert.Equal(("Ekran 3", AutomationControlType.TabItem, null), tab);
        Assert.Equal(["Ekran 2"], chosen);
        Assert.Equal(["choose 2"], ran);
        Assert.Equal(1, alone);
    }

    [Fact]
    public async Task With_the_keyboard_one_comes_to_the_chosen_tab_and_with_the_arrows_to_the_others()
    {
        var (stops, way) = await LookThread.RunAsync(() =>
        {
            var strip = Strip(4, chosen: 1);
            Lay(strip, 1000);
            return (
                Enumerable.Range(0, 4).Where(index => KeyboardNavigation.GetIsTabStop(Tab(strip, index))).ToList(),
                new[] { (Key.Right, 1), (Key.Left, 1), (Key.Home, 2), (Key.End, 1), (Key.Right, 3), (Key.Left, 0), (Key.Down, 1) }.Select(step => From(strip, step.Item2, step.Item1)).ToList());
        });

        Assert.Equal([1], stops);
        Assert.Equal([2, 0, 0, 3, null, null, null], way);

        // Without a window nothing has the keyboard, so WPF notes only which element wanted it.
        static int? From(TabStripPanel strip, int tab, Key key)
        {
            var scope = FocusManager.GetFocusScope(strip);
            FocusManager.SetFocusedElement(scope, null);
            var taken = NoWindow.Press(key, Tab(strip, tab));
            var to = FocusManager.GetFocusedElement(scope) as TabHeader;
            Assert.Equal(taken, to is not null);
            return to is null ? null : strip.Children.IndexOf(to);
        }
    }

    [Theory]
    [InlineData(Key.Enter)]
    [InlineData(Key.Space)]
    public async Task The_tab_the_keyboard_is_on_is_chosen_with_Enter_and_with_Space(Key key)
    {
        var ran = await LookThread.RunAsync(() =>
        {
            var log = new List<string>();
            var tab = new TabHeader { Title = "Stok Kartları", Command = new Note(log, "choose"), CommandParameter = 3 };
            Themed.Show(tab);
            NoWindow.Press(key, tab);
            return log;
        });

        Assert.Equal(["choose 3"], ran);
    }

    [Fact]
    public async Task The_plus_stands_right_behind_the_last_tab_until_the_room_ends()
    {
        var (roomy, full) = await LookThread.RunAsync(() => (PlusBehind(3), PlusBehind(12)));

        Assert.Equal((600, 600), roomy);
        Assert.Equal((864, 864), full);

        static (double Last, double Plus) PlusBehind(int tabs)
        {
            var strip = Strip(tabs, chosen: tabs - 1);
            Lay(strip, 892);
            return (Box(Tab(strip, tabs - 1), strip).Right, Box((FrameworkElement)strip.Children[tabs], strip).Left);
        }
    }

    [Fact]
    public async Task The_strip_goes_to_the_tab_that_is_chosen_and_the_wheel_away_from_it_while_it_stays_in_sight()
    {
        var (first, wheeled, back) = await LookThread.RunAsync(() =>
        {
            var strip = Strip(14, chosen: 0);
            Lay(strip, 500);

            Tab(strip, 0).IsSelected = false;
            Tab(strip, 13).IsSelected = true;
            strip.UpdateLayout();
            var atEnd = Seen(strip);

            Wheel(strip, 20);
            var atBeginning = Seen(strip);

            Tab(strip, 13).IsSelected = false;
            Tab(strip, 7).IsSelected = true;
            strip.UpdateLayout();
            return (atEnd, atBeginning, Seen(strip));
        });

        // 472 units are six whole tabs of 72 and a part of a seventh.
        Assert.Equal([8, 9, 10, 11, 12, 13], first);
        Assert.Equal([0, 1, 2, 3, 4, 13], wheeled);
        Assert.Contains(7, back);
    }

    [Theory]
    [MemberData(nameof(WhatHappens))]
    public async Task What_the_wheel_has_brought_into_sight_stays_where_it_is_when_something_happens_to_a_tab(string what)
    {
        var (before, after) = await LookThread.RunAsync(() =>
        {
            var strip = Strip(14, chosen: 0);
            Lay(strip, 500);
            Wheel(strip, -20);
            var last = Tab(strip, 13);
            var place = LayoutInformation.GetLayoutSlot(last);

            Happenings[what](strip);
            strip.UpdateLayout();
            return (place, LayoutInformation.GetLayoutSlot(last));
        });

        Assert.Equal(new Rect(400, 0, 72, 36), before);
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task The_strip_goes_back_to_the_chosen_tab_when_it_gets_another_room()
    {
        var (wheeled, resized) = await LookThread.RunAsync(() =>
        {
            var strip = Strip(14, chosen: 8);
            Lay(strip, 500);
            Wheel(strip, 20);
            var atBeginning = Seen(strip);

            strip.Width = 540;
            strip.UpdateLayout();
            return (atBeginning, Seen(strip));
        });

        Assert.Equal([0, 1, 2, 3, 4, 8], wheeled);
        Assert.Equal([2, 3, 4, 5, 6, 7, 8], resized);
    }

    /// <summary>It shows that there are more, without a word that is cut hard.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2)]
    public async Task A_tab_fades_away_when_it_is_not_seen_whole_and_only_then(double scale)
    {
        var (roomy, full) = await LookThread.RunAsync(() => (Fading(8, 894), Fading(14, 500)));

        Assert.Empty(roomy);
        Assert.Equal([6], full);

        List<int> Fading(int tabs, double width)
        {
            var strip = Strip(tabs, chosen: 1);
            strip.Resources = Themed.Theme;
            Themed.Lay(strip, new Size(width, 36), scale);
            return [.. Enumerable.Range(0, tabs).Where(index => Tab(strip, index) is { OpacityMask: not null, ActualWidth: > 0 } tab && LayoutInformation.GetLayoutSlot(tab).Width > 0)];
        }
    }

    [Theory]
    [InlineData(State.Usual, false, true)]
    [InlineData(State.UnderMouse, false, false)]
    [InlineData(State.Usual, true, false)]
    public async Task A_line_divides_a_tab_from_the_next_one_where_no_ground_of_its_own_does(State state, bool chosen, bool expected)
    {
        var seen = await LookThread.RunAsync(() =>
        {
            var tab = new TabHeader { Title = "Stok Kartları", IsSelected = chosen };
            Themed.Show(tab);
            States.Put(tab, state);
            return Themed.Part<Border>(tab, "Divider").Visibility == Visibility.Visible;
        });

        Assert.Equal(expected, seen);
    }

    [Fact]
    public async Task The_strip_goes_to_the_tab_the_keyboard_comes_to()
    {
        var (before, after) = await LookThread.RunAsync(() =>
        {
            var strip = Strip(14, chosen: 0);
            Lay(strip, 500);
            var atFirst = Seen(strip);

            // WPF asks for this when an element gets the keyboard; here the cross does.
            Themed.Part<Button>(Tab(strip, 12), "Cross").BringIntoView();
            strip.UpdateLayout();
            return (atFirst, Seen(strip));
        });

        Assert.DoesNotContain(12, before);
        Assert.Contains(12, after);
        Assert.Contains(0, after);
    }

    /// <summary>The cross comes out at the tab the keyboard is on and goes from the one before, and for both WPF measures the strip anew.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2)]
    public async Task Every_tab_is_seen_whole_while_the_keyboard_is_on_it(double scale)
    {
        var seen = await LookThread.RunAsync(() =>
        {
            var strip = Strip(14, chosen: 0);
            strip.Resources = Themed.Theme;
            Themed.Lay(strip, new Size(500, 36), scale);
            return Enumerable.Range(0, 14).Where(index =>
            {
                States.PutKeyboardInto(Tab(strip, index), true);
                Tab(strip, index).BringIntoView();
                strip.UpdateLayout();
                var whole = Seen(strip).Contains(index);
                States.PutKeyboardInto(Tab(strip, index), false);
                return whole;
            }).ToList();
        });

        Assert.Equal(Enumerable.Range(0, 14), seen);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2)]
    public async Task The_line_of_the_tab_before_it_does_not_show_beside_the_chosen_one(double scale)
    {
        var (beforeChosen, beforeOther, line) = await LookThread.RunAsync(() =>
        {
            var stage = new ContentControl { Resources = Themed.Theme, Style = (Style)Themed.Theme["Ground"], Content = Strip(3, chosen: 1) };
            var picture = Picture.Of(stage, new Size(628, 36), scale);
            return (Around(picture, 200), Around(picture, 600), Themed.Colour("LineOnNavyBrush"));
        });

        Assert.DoesNotContain(line, beforeChosen);
        Assert.Contains(line, beforeOther);

        List<Color> Around(Picture picture, double edge) => [.. Enumerable.Range((int)(edge * scale) - 4, 8).Select(x => picture[x, (int)(20 * scale)])];
    }

    /// <summary>The ground of a tab begins a little to the left of it, on the line of the tab before it. Before the first one the strip ends. It has a ground under the mouse, and when it is chosen.</summary>
    [Theory]
    [MemberData(nameof(GroundsAndScales))]
    public async Task The_first_tab_does_not_paint_on_what_stands_beside_the_strip(State state, double scale)
    {
        var (beside, head) = await LookThread.RunAsync(() =>
        {
            var strip = Strip(2, chosen: state == State.Usual ? 0 : -1);
            States.Put(Tab(strip, 0), state);
            var panelHead = new Border { Width = 40, Background = Themed.Brush("PanelHeadBrush") };
            var picture = Picture.Of(new DockPanel { Resources = Themed.Theme, UseLayoutRounding = true, Children = { panelHead, strip } }, new Size(640, 36), scale);
            return (Enumerable.Range(0, picture.Height).Select(y => picture[(int)(40 * scale) - 1, y]).Distinct(), Themed.Colour("PanelHeadBrush"));
        });

        Assert.Equal([head], beside);
    }

    /// <summary>Keeping to its own edge is no loss to it: what has room in the strip is there whole.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2)]
    public async Task A_strip_with_room_for_all_its_tabs_is_not_cut_off(double scale)
    {
        var cut = await LookThread.RunAsync(() =>
        {
            var stage = new DockPanel { Resources = Themed.Theme, UseLayoutRounding = true, Children = { Strip(3, chosen: 0) } };
            Themed.Lay(stage, new Size(640, 36), scale);
            return Themed.CutOff(stage);
        });

        Assert.Empty(cut);
    }

    /// <summary>Chosen it covers the line of the tab before it. The first has none before it, and what stands beside the strip is not its own.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2)]
    public async Task The_first_tab_does_not_stand_over_what_is_beside_the_strip(double scale)
    {
        var (beside, first, navy, page) = await LookThread.RunAsync(() =>
        {
            var rail = new Border { Width = 40, Background = Themed.Brush("NavyBrush") };
            var stage = new DockPanel { Resources = Themed.Theme, Children = { rail, Strip(2, chosen: 0) } };
            var picture = Picture.Of(stage, new Size(640, 36), scale);
            var (edge, lowest) = ((int)(40 * scale), picture.Height - 1);
            return (picture[edge - 1, lowest], picture[edge, lowest], Themed.Colour("NavyBrush"), Themed.Colour("PageBrush"));
        });

        Assert.Equal((navy, page), (beside, first));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    public async Task The_chosen_tab_is_joined_to_the_bar_below_it(double scale)
    {
        var (chosen, other, page, navy) = await LookThread.RunAsync(() =>
        {
            var strip = Strip(2, chosen: 0);
            strip.Resources = Themed.Theme;
            var picture = Picture.Of(strip, new Size(600, 36), scale);
            var lowest = picture.Height - 1;
            return (picture[(int)(100 * scale), lowest], picture[(int)(300 * scale), lowest], Themed.Colour("PageBrush"), Themed.Colour("NavyBrush"));
        });

        Assert.Equal(page, chosen);
        Assert.Equal(navy, other);
    }

    private static TabStripPanel Strip(int count, int chosen)
    {
        var strip = new TabStripPanel();
        for (var index = 0; index < count; index++)
        {
            strip.Children.Add(new TabHeader { Title = $"Ekran {index + 1}", Icon = Icons.Material.Filled.Inventory2, IsSelected = index == chosen });
        }

        strip.Children.Add(new Border { Width = 28 });
        return strip;
    }

    private static TabHeader Tab(TabStripPanel strip, int index) => (TabHeader)strip.Children[index];

    private static void Lay(TabStripPanel strip, double width)
    {
        strip.Width = width;
        Themed.Show(strip);
    }

    /// <param name="lines">Towards the first tab; below zero towards the last one.</param>
    private static void Wheel(TabStripPanel strip, int lines)
    {
        strip.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, Mouse.MouseWheelDeltaForOneLine * lines) { RoutedEvent = Mouse.MouseWheelEvent });
        strip.UpdateLayout();
    }

    /// <summary>The tabs that are seen whole.</summary>
    private static List<int> Seen(TabStripPanel strip) =>
        [.. Enumerable.Range(0, strip.Children.Count - 1).Where(index => LayoutInformation.GetLayoutSlot(Tab(strip, index)).Width >= 72)];

    private static Rect Box(FrameworkElement element, Visual within) => element.TransformToAncestor(within).TransformBounds(new Rect(element.RenderSize));

    private static AutomationPeer PeerOf(UIElement element) => UIElementAutomationPeer.CreatePeerForElement(element);

    private sealed class Note(List<string> log, string what) : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => log.Add($"{what} {parameter}");
    }
}
