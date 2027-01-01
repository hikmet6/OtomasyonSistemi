using System.Windows;
using System.Windows.Controls;
using Otomasyon.Desktop.Core.Sessions;
using Otomasyon.Desktop.Look;

namespace Otomasyon.Desktop.Settings;

/// <summary>The address of the server, asked there before it counts.</summary>
internal sealed partial class ServerForm : UserControl
{
    private readonly ServerCheck check;
    private bool isGone;

    /// <param name="current">The one that is worked with; null at the first start.</param>
    /// <param name="canCancel">Whether there is anything to go back to.</param>
    public ServerForm(ServerCheck check, Uri? current, bool canCancel)
    {
        this.check = check;
        InitializeComponent();
        AddressBox.Text = current?.GetComponents(UriComponents.SchemeAndServer, UriFormat.SafeUnescaped) ?? "";
        CancelButton.Visibility = canCancel ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.Click += (_, _) => Cancelled?.Invoke();
        ConnectButton.Click += (_, _) => Connect();
    }

    /// <summary>Our server answers there.</summary>
    public event Action<Uri>? Found;

    public event Action? Cancelled;

    public void TakeFocus()
    {
        AddressBox.Focus();
        AddressBox.SelectAll();
    }

    public void Say(string text) => Note.Say(text, NoteKind.Error);

    /// <summary>The form is not shown any more: an answer that is still on its way counts for nothing.</summary>
    public void Leave() => isGone = true;

    private async void Connect()
    {
        if (!ServerAddress.TryRead(AddressBox.Text, out var address, out var problem))
        {
            Say(problem);
            TakeFocus();
            return;
        }

        // One can go back meanwhile: an address that is not there takes its time.
        AddressBox.IsEnabled = ConnectButton.IsEnabled = false;
        Note.Say(ProgramTexts.Asking);
        try
        {
            problem = await check.ProblemAtAsync(address);
        }
        finally
        {
            AddressBox.IsEnabled = ConnectButton.IsEnabled = true;
            Note.Say(null);
        }

        if (isGone)
        {
            return;
        }

        if (problem is null)
        {
            Found?.Invoke(address);
            return;
        }

        Say(problem);
        if (Window.GetWindow(this) is { IsActive: true })
        {
            TakeFocus();
        }
    }
}
