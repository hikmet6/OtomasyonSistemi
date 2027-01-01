using System.Windows.Controls;
using System.Windows.Input;
using Otomasyon.Desktop.Tests.Look;
using Otomasyon.Desktop.Windows;

namespace Otomasyon.Desktop.Tests.Windows;

/// <summary>What is asked before something is lost: whoever presses in a hurry loses nothing.</summary>
public sealed class QuestionsTests
{
    private static readonly Question Question = new("Kapatılsın mı?", "Kaydedilmemiş bilgiler kaybolur.", "Kapat", "ayse: 3 sekmesi açık", "mehmet: 2 sekmesi açık");

    [Theory]
    [InlineData("Kapat", true)]
    [InlineData("Vazgeç", false)]
    [InlineData(null, false)]
    public Task Only_the_button_that_says_so_is_a_yes(string? pressed, bool isYes) => LookThread.RunAsync(async () =>
    {
        var questions = new Questions(window =>
        {
            if (pressed is not null)
            {
                Seen.In(window).Press(pressed);
            }
        });

        Assert.Equal(isYes, await questions.AskAsync(Question));
    });

    [Fact]
    public Task It_says_everything_it_is_about() => LookThread.RunAsync(() =>
    {
        var window = new QuestionWindow(Question);

        Assert.Equal("Kapatılsın mı?", window.Title);
        Assert.Equal(["Kaydedilmemiş bilgiler kaybolur.", "ayse: 3 sekmesi açık", "mehmet: 2 sekmesi açık", "Vazgeç", "Kapat"], Seen.In(window).Texts);
    });

    [Fact]
    public Task Escape_and_an_Enter_in_a_hurry_are_a_no() => LookThread.RunAsync(() =>
    {
        var window = new QuestionWindow(Question);
        var seen = Seen.In(window);

        Assert.True(seen.Button("Vazgeç").IsCancel);
        Assert.Same(seen.Button("Vazgeç"), FocusManager.GetFocusedElement(window));
        Assert.DoesNotContain(seen.All<Button>(), button => button.IsDefault);
    });

    /// <summary>A web view does not bear a window that waits inside an event of its own.</summary>
    [Fact]
    public Task It_is_asked_when_the_event_is_over_that_wants_to_know() => LookThread.RunAsync(async () =>
    {
        var shown = 0;
        var asking = new Questions(_ => shown++).AskAsync(Question);

        Assert.Equal(0, shown);
        await asking;
        Assert.Equal(1, shown);
    });
}
