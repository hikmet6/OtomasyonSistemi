using System.Windows;
using System.Windows.Input;

namespace Otomasyon.Desktop.Start;

/// <summary>What stands on the screen when the program did not get as far as its main window.</summary>
internal sealed class ProblemWindow : Window
{
    public ProblemWindow(Problem problem)
    {
        Title = ProgramTexts.Name;
        (Width, Height, ResizeMode) = (520, 360, ResizeMode.NoResize);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(StyleProperty, "Ground");
        var card = new ProblemCard(problem);
        card.CloseWanted += Close;
        card.Again += () =>
        {
            IsAgain = true;
            Close();
        };
        Content = card;
        Activated += (_, _) =>
        {
            if (Keyboard.FocusedElement is null or Window)
            {
                card.TakeFocus();
            }
        };
    }

    /// <summary>Whether the person wants the start tried once more; otherwise the program ends with this window.</summary>
    public bool IsAgain { get; private set; }
}
