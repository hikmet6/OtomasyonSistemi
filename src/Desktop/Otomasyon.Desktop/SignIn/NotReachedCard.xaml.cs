using Otomasyon.Desktop.Look;

namespace Otomasyon.Desktop.SignIn;

/// <summary>The server was not reached, or did not answer.</summary>
internal sealed partial class NotReachedCard : SignInStep
{
    public NotReachedCard()
    {
        InitializeComponent();
        AgainButton.Click += (_, _) => Again?.Invoke();
        AddressButton.Click += (_, _) => AddressWanted?.Invoke();
        BackButton.Click += (_, _) => Back?.Invoke();
    }

    public event Action? Again;

    public event Action? AddressWanted;

    public event Action? Back;

    protected override Note Outcome => Note;

    public void SayReason(string text)
    {
        Card.Text = text;
        Say(ProgramTexts.LastTry(DateTime.Now), NoteKind.Quiet);
    }

    public override void TakeFocus() => AgainButton.Focus();
}
