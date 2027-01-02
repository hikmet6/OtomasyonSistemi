using Otomasyon.Desktop.Look;

namespace Otomasyon.Desktop.SignIn;

/// <summary>The password was right, and the computer waits for an administrator: how they find it, and where.</summary>
internal sealed partial class WaitingCard : SignInStep
{
    public WaitingCard(string computerName)
    {
        InitializeComponent();
        ComputerName.Text = computerName;
        AgainButton.Click += (_, _) => Again?.Invoke();
        OtherButton.Click += (_, _) => Back?.Invoke();
    }

    public event Action? Again;

    public event Action? Back;

    /// <summary>It keeps the password for the next try.</summary>
    public override bool IsInUse => true;

    protected override Note Outcome => Note;

    public override void TakeFocus() => AgainButton.Focus();
}
