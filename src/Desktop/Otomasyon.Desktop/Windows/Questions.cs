using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Otomasyon.Desktop.Look;

namespace Otomasyon.Desktop.Windows;

/// <summary>What is asked before something is lost.</summary>
/// <param name="Yes">The word on the button that does it. The other one leaves everything as it is.</param>
/// <param name="Lines">What it is about, one below the other.</param>
internal sealed record Question(string Title, string Text, string Yes, params IReadOnlyList<string> Lines);

/// <summary>Asks the person in a small window and waits for the answer.</summary>
/// <param name="showOver">Shows a window over ours and returns when it is closed.</param>
internal sealed class Questions(Action<Window> showOver)
{
    /// <param name="isWanted">Looked at just before the window comes: what was asked for may be over by then.</param>
    /// <returns>True only for a yes.</returns>
    public async Task<bool> AskAsync(Question question, Func<bool>? isWanted = null)
    {
        // Out of the event it is asked in: a web view does not bear a window that waits inside one of its own.
        await Dispatcher.Yield();
        if (isWanted?.Invoke() == false)
        {
            return false;
        }

        var window = new QuestionWindow(question);
        showOver(window);
        return window.IsYes;
    }
}

/// <summary>Escape and the cross are a no, and the keyboard is on the no: an Enter pressed in a hurry loses nothing.</summary>
internal sealed class QuestionWindow : SmallWindow
{
    public QuestionWindow(Question question)
    {
        Title = question.Title;
        Text = question.Text;
        if (question.Lines.Count > 0)
        {
            var lines = new StackPanel();
            foreach (var line in question.Lines)
            {
                lines.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, LineHeight = 19 });
            }

            Content = lines;
        }

        var no = new Button { Content = ProgramTexts.Cancel, IsCancel = true };
        var yes = new Button { Content = question.Yes };
        yes.Click += (_, _) =>
        {
            IsYes = true;
            Close();
        };
        Buttons = new ButtonRow { Children = { no, yes } };
        FocusManager.SetFocusedElement(this, no);
    }

    public bool IsYes { get; private set; }
}
