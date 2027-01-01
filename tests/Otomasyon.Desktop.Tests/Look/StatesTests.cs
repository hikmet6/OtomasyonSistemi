using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>Everything of the look in each of its states: one sees which one it is in, and can read it there.</summary>
public sealed class StatesTests
{
    public static TheoryData<string> Buttons => [.. Sample.All.Keys.Where(name => name.Contains("button") || name.StartsWith("check box"))];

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
            // What is switched off shows by its faint edge that there is nothing to press.
            if (state != State.SwitchedOff || ink.Colour != line)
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

        Assert.False(usual.IsSameAs(now));
    }

    [Theory]
    [MemberData(nameof(Buttons))]
    public async Task A_button_gives_way_when_it_is_pressed(string name)
    {
        var (underMouse, pressed) = await LookThread.RunAsync(() => (Drawn(name, State.UnderMouse), Drawn(name, State.Pressed)));

        Assert.False(underMouse.IsSameAs(pressed));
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

            // What scrolls cuts off what does not fit, as it should.
            return Themed.Parts<FrameworkElement>(element)
                .Where(part => part is not ScrollContentPresenter && LayoutInformation.GetLayoutClip(part) is not null)
                .Select(part => $"{part.GetType().Name} {part.Name}")
                .ToList();
        });

        Assert.Empty(cut);
    }

    private static Picture Drawn(string name, State state)
    {
        var sample = Sample.All[name];
        var stage = Themed.Show(sample.Make());
        States.Put((FrameworkElement)stage.Children[0], state);

        // With room around it for the ring of the keyboard.
        return Picture.Of(new Border { Padding = new Thickness(6), Background = Themed.Brush(sample.Grounds[0]), Child = stage }, new Size(200, 60));
    }
}