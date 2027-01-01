using System.Windows.Controls;
using Otomasyon.Desktop.Look;

namespace Otomasyon.Desktop.SignIn;

/// <summary>One step of the sign-in: a card, and on it a place for what came of the last try.</summary>
internal abstract class SignInStep : UserControl
{
    protected abstract Note Outcome { get; }

    public void Say(string? text, NoteKind kind = NoteKind.Error) => Outcome.Say(text, kind);

    /// <summary>The keyboard goes where the person goes on.</summary>
    public abstract void TakeFocus();
}
