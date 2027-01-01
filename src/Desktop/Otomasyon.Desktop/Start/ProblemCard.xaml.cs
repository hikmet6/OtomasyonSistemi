using System.Windows;
using System.Windows.Controls;
using Otomasyon.Desktop.Look;

namespace Otomasyon.Desktop.Start;

/// <summary>Says a <see cref="Problem"/> in the middle of a window, with the ways out of it.</summary>
internal sealed partial class ProblemCard : UserControl
{
    /// <summary>Where Microsoft offers the runtime, for a person to read and choose from. No file is fetched by the program.</summary>
    public const string RuntimePage = "https://developer.microsoft.com/microsoft-edge/webview2/";

    public ProblemCard(Problem problem)
    {
        Problem = problem;
        InitializeComponent();
        (Card.Title, Card.Text) = (problem.Title, problem.Text);
        RuntimeButton.Visibility = problem.NeedsRuntime ? Visibility.Visible : Visibility.Collapsed;
        RuntimeButton.Click += (_, _) => RuntimeWanted?.Invoke();
        AgainButton.Click += (_, _) => Again?.Invoke();
        CloseButton.Click += (_, _) => CloseWanted?.Invoke();
    }

    public event Action? Again;

    public event Action? RuntimeWanted;

    public event Action? CloseWanted;

    public Problem Problem { get; }

    /// <summary>It was tried again, and nothing has changed.</summary>
    public void SayStill()
    {
        // Not there before: an empty one would hold a gap open.
        if (Card.Content is not Note note)
        {
            Card.Content = note = new Note();
        }

        note.Say(ProgramTexts.LastTry(DateTime.Now));
    }

    public void TakeFocus() => AgainButton.Focus();
}
