using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Otomasyon.Desktop.Look;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>Everything of the look in each of its states: one sees which one it is in, and can read it there.</summary>
public sealed class StatesTests
{
    /// <summary>Two tones no farther apart than this, of 255, look the same to whoever does not know that there are two.</summary>
    private const int Alike = 10;

    public static TheoryData<string> Names => [.. Sample.All.Keys];

    public static TheoryData<string> Buttons => [.. Sample.All.Keys.Where(name => name.Contains("button") || name.StartsWith("check box") || name.StartsWith("row of a menu"))];

    public static MatrixTheoryData<string, double> NamesAndScales => new(Sample.All.Keys, [1, 1.25, 1.5, 1.75, 2]);

    public static TheoryData<string, State> NamesAndStates
    {
        get
        {
            var rows = new TheoryData<string, State>();
            foreach (var (name, sample) in Sample.All)
            {
                foreach (var state in Enum.GetValues<State>().Except([State.Usual, .. sample.Quiet]))
                {
                    rows.Add(name, state);
                }
            }

            return rows;
        }
    }

    public static TheoryData<string, State, string> NamesStatesAndGrounds
    {
        get
        {
            var rows = new TheoryData<string, State, string>();
            foreach (var (name, sample) in Sample.All)
            {
                foreach (var state in Enum.GetValues<State>())
                {
                    foreach (var ground in sample.Grounds)
                    {
                        rows.Add(name, state, ground);
                    }
                }
            }

            return rows;
        }
    }

    /// <summary>Text 4.5:1, icons, signs and edges 3:1; also where something is switched off, for which the rules of the web would ask for nothing.</summary>
    [Theory]
    [MemberData(nameof(NamesStatesAndGrounds))]
    public async Task What_is_written_and_drawn_stands_out_from_its_ground(string name, State state, string ground)
    {
        var (inks, line) = await LookThread.RunAsync(() =>
        {
            var stage = Themed.Show(Sample.All[name].Make());
            States.Put((FrameworkElement)stage.Children[0], state);
            return (Painting.Of(stage, Themed.Colour(ground)), Themed.Colour("LineBrush"));
        });

        Assert.NotEmpty(inks);
        Assert.All(inks, ink =>
        {
            // What is switched off shows by its faint edge that there is nothing to press, and a line between two things nobody has to find.
            if (!(state == State.SwitchedOff && ink.Colour == line) && ink.Where != "sign (Divider)")
            {
                Assert.True(ink.Contrast >= (ink.IsText ? 4.5 : 3), $"{ink.Where}: {ink.Colour} on {ink.Ground} is {ink.Contrast:0.00}:1");
            }
        });
    }

    [Theory]
    [MemberData(nameof(NamesAndStates))]
    public async Task Every_state_is_seen(string name, State state)
    {
        var (usual, now) = await LookThread.RunAsync(() => (Drawn(name, State.Usual), Drawn(name, state)));

        Assert.InRange(usual.Difference(now), Alike + 1, 255);
    }

    [Theory]
    [MemberData(nameof(Buttons))]
    public async Task A_button_gives_way_when_it_is_pressed(string name)
    {
        var (underMouse, pressed) = await LookThread.RunAsync(() => (Drawn(name, State.UnderMouse), Drawn(name, State.Pressed)));

        Assert.InRange(underMouse.Difference(pressed), Alike + 1, 255);
    }

    [Theory]
    [InlineData("button of the rail", "button of the rail, its panel open")]
    [InlineData("tab", "tab, chosen")]
    [InlineData("check box", "check box, checked")]
    [InlineData("choice", "choice, chosen")]
    [InlineData("row of a list", "row of a list, chosen")]
    [InlineData("row of a tree", "row of a tree, chosen")]
    [InlineData("row of a tree with rows below it", "row of a tree with rows below it, open")]
    public async Task What_is_chosen_checked_or_open_is_told_from_what_is_not(string one, string other)
    {
        var (usual, marked) = await LookThread.RunAsync(() => (Drawn(one, State.Usual), Drawn(other, State.Usual)));

        Assert.InRange(usual.Difference(marked), Alike + 1, 255);
    }

    /// <summary>The words beside it have a tone of their own, in which an icon would look nearly as it does when it works.</summary>
    [Theory]
    [InlineData("row of a menu")]
    [InlineData("button as a row, with an icon")]
    [InlineData("icon button")]
    public async Task An_icon_that_is_switched_off_has_the_tone_for_that(string name)
    {
        var (icons, tone) = await LookThread.RunAsync(() =>
        {
            var stage = Themed.Show(Sample.All[name].Make());
            States.Put((FrameworkElement)stage.Children[0], State.SwitchedOff);
            return (Themed.Parts<MaterialIcon>(stage).Select(icon => ((SolidColorBrush)icon.Foreground).Color).ToList(), Themed.Colour("SwitchedOffIconBrush"));
        });

        Assert.NotEmpty(icons);
        Assert.All(icons, icon => Assert.Equal(tone, icon));
    }

    /// <summary>It would say that all is done.</summary>
    [Fact]
    public async Task A_progress_bar_whose_end_nobody_knows_does_not_look_full()
    {
        var (unknown, full) = await LookThread.RunAsync(() => (Drawn(new ProgressBar { IsIndeterminate = true, Width = 100 }), Drawn(new ProgressBar { Value = 100, Width = 100 })));

        Assert.InRange(unknown.Difference(full), Alike + 1, 255);

        static Picture Drawn(ProgressBar bar) => StatesTests.Drawn(new Sample(() => bar, "PageBrush"), State.Usual);
    }

    /// <summary>In a smaller one the lines of its drawing run into each other.</summary>
    [Theory]
    [MemberData(nameof(Names))]
    public async Task No_icon_is_smaller_than_16_units(string name)
    {
        var sides = await LookThread.RunAsync(() => Themed.Parts<MaterialIcon>(Themed.Show(Sample.All[name].Make()))
            .Where(icon => icon.Visibility == Visibility.Visible).Select(icon => Math.Min(icon.ActualWidth, icon.ActualHeight)).ToList());

        Assert.All(sides, side => Assert.InRange(side, 16, IconText.Field));
    }

    /// <summary>Not by a hair either, which WPF does on some scales when it puts a part onto whole pixels but not the room around it.</summary>
    [Theory]
    [MemberData(nameof(NamesAndScales))]
    public async Task Nothing_is_cut_off_at_any_scale(string name, double scale)
    {
        var cut = await LookThread.RunAsync(() =>
        {
            var element = Sample.All[name].Make();
            (element.HorizontalAlignment, element.VerticalAlignment) = (HorizontalAlignment.Left, VerticalAlignment.Top);
            var stage = new ContentControl { Resources = Themed.Theme, Style = (Style)Themed.Theme["Ground"], Content = element };
            Themed.Lay(stage, new Size(300, 60), scale);
            return Themed.CutOff(element);
        });

        Assert.Empty(cut);
    }

    private static Picture Drawn(string name, State state) => Drawn(Sample.All[name], state);

    private static Picture Drawn(Sample sample, State state)
    {
        var stage = Themed.Show(sample.Make());
        States.Put((FrameworkElement)stage.Children[0], state);

        // With room around it for the ring of the keyboard.
        return Picture.Of(new Border { Padding = new Thickness(6), Background = Themed.Brush(sample.Grounds[0]), Child = stage }, new Size(200, 60));
    }
}