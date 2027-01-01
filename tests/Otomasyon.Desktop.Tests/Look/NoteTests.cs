using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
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

    private static double Height(Note note, string? text)
    {
        note.Say(text);
        note.Measure(new Size(200, double.PositiveInfinity));
        return note.DesiredSize.Height;
    }
}
