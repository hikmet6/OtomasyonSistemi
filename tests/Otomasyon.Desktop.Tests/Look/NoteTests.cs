using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using Otomasyon.Desktop.Look;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>The sentence about what has just been done.</summary>
public sealed class NoteTests
{
    [Fact]
    public async Task It_takes_room_only_while_it_says_something()
    {
        var heights = await LookThread.RunAsync(() =>
        {
            var note = new Note();
            return new[] { Height(note, null), Height(note, "Şifre gerekli."), Height(note, "") };
        });

        Assert.Equal(0, heights[0]);
        Assert.True(heights[1] > 0);
        Assert.Equal(0, heights[2]);
    }

    [Theory]
    [InlineData(NoteKind.Quiet, "QuietTextBrush")]
    [InlineData(NoteKind.Fine, "FineBrush")]
    [InlineData(NoteKind.Warning, "WarningBrush")]
    [InlineData(NoteKind.Error, "ErrorBrush")]
    public async Task How_it_is_meant_is_seen(NoteKind kind, string brush)
    {
        var (seen, expected) = await LookThread.RunAsync(() =>
        {
            var note = new Note();
            Themed.Show(note);
            note.Say("Şifre gerekli.", kind);
            return (((SolidColorBrush)note.Foreground).Color, Themed.Colour(brush));
        });

        Assert.Equal(expected, seen);
    }

    /// <summary>The keyboard is somewhere else when it comes, and the eyes may be too.</summary>
    [Fact]
    public async Task A_screen_reader_says_it_as_soon_as_it_comes()
    {
        var setting = await LookThread.RunAsync(() => UIElementAutomationPeer.CreatePeerForElement(new Note()).GetLiveSetting());

        Assert.Equal(AutomationLiveSetting.Assertive, setting);
    }

    /// <summary>
    /// A screen reader that is at another place has not asked for the sentence, and without having been asked for WPF has nobody who could tell it. So whoever
    /// speaks sees to that first. That one is listening WPF keeps to itself: it is said by reflection.
    /// </summary>
    [Fact]
    public async Task Also_the_first_one_is_said_and_to_nobody_while_none_listens()
    {
        var heard = await LookThread.RunAsync(() =>
        {
            var (note, line, unheard, empty) = (new Note(), new TextBlock(), new Note(), new Note());
            unheard.Say("Şifre gerekli.");
            Listen("AddEvent");
            try
            {
                note.Say("Şifre gerekli.");
                line.SayAloud();
                empty.Say(null);
            }
            finally
            {
                Listen("RemoveEvent");
            }

            return new UIElement[] { note, line, unheard, empty }.Select(words => UIElementAutomationPeer.FromElement(words) is not null).ToArray();
        });

        Assert.Equal([true, true, false, false], heard);

        static void Listen(string how) => typeof(UIElementAutomationPeer).Assembly.GetType("MS.Internal.Automation.EventMap", throwOnError: true)!
            .GetMethod(how, BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [AutomationElementIdentifiers.LiveRegionChangedEvent.Id]);
    }

    private static double Height(Note note, string? text)
    {
        note.Say(text);
        note.Measure(new Size(200, double.PositiveInfinity));
        return note.DesiredSize.Height;
    }
}
