using System.Windows;
using Otomasyon.Desktop.Look;

namespace Otomasyon.Desktop.SignIn;

/// <summary>The password of somebody who was chosen, or the name and the password of somebody who was not.</summary>
internal sealed partial class PasswordCard : SignInStep
{
    private readonly string? chosen;
    private readonly Func<bool> isCapsLockOn;

    /// <param name="chosen">Whose password it is; null: there is a box for the name too.</param>
    /// <param name="canGoBack">Whether there is anybody to choose.</param>
    public PasswordCard(string? chosen, bool canGoBack, Func<bool> isCapsLockOn)
    {
        this.chosen = chosen;
        this.isCapsLockOn = isCapsLockOn;
        InitializeComponent();
        ChosenName.Text = chosen;
        Chosen.Visibility = chosen is null ? Visibility.Collapsed : Visibility.Visible;
        NameBox.Visibility = chosen is null ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = canGoBack ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Click += (_, _) => Back?.Invoke();
        SignInButton.Click += (_, _) => Submit();
        NameBox.TextChanged += (_, _) => UseChanged?.Invoke();
        PasswordBox.PasswordChanged += (_, _) => UseChanged?.Invoke();

        // The lock may have been pressed in another program: so it is looked at also when the keyboard comes here.
        PreviewKeyDown += (_, _) => SayCapsLock();
        PreviewKeyUp += (_, _) => SayCapsLock();
        PasswordBox.GotKeyboardFocus += (_, _) => SayCapsLock();
        SayCapsLock();
    }

    /// <summary>The name and the password.</summary>
    public event Action<string, string>? Submitted;

    public event Action? Back;

    /// <summary><see cref="IsInUse"/> may have changed.</summary>
    public event Action? UseChanged;

    /// <summary>Who has chosen a name types the password next.</summary>
    public override bool IsInUse => chosen is not null || NameBox.Text.Length > 0 || !Field.GetIsEmpty(PasswordBox);

    protected override Note Outcome => Note;

    /// <summary>It is the same person again, whose session ended: everything of theirs is still there.</summary>
    public void SaySessionEnded() => (Card.Title, Card.Text) = (ProgramTexts.SessionEnded, ProgramTexts.SessionEndedText);

    public override void TakeFocus()
    {
        if (chosen is null && NameBox.Text.Length == 0)
        {
            NameBox.Focus();
        }
        else
        {
            PasswordBox.Focus();
        }
    }

    private void Submit()
    {
        var name = chosen ?? NameBox.Text;
        if (string.IsNullOrWhiteSpace(name))
        {
            Say(ProgramTexts.NameMissing);
            NameBox.Focus();
        }
        else if (Field.GetIsEmpty(PasswordBox))
        {
            Say(ProgramTexts.PasswordMissing);
            PasswordBox.Focus();
        }
        else
        {
            var password = PasswordBox.Password;
            // At once, whatever will come of it: nobody finds it there who comes to the computer later.
            PasswordBox.Clear();
            Submitted?.Invoke(name, password);
        }
    }

    private void SayCapsLock() => CapsLock.Say(isCapsLockOn() ? ProgramTexts.CapsLock : null, NoteKind.Warning);
}
