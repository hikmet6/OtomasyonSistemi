using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Shapes;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Desktop.Shell;

/// <summary>The light bar below the pages: the last message and when it came, and at the right the server, the live connection and the version.</summary>
internal sealed partial class BottomBar : UserControl, IDisposable
{
    private ITimer? untilShown;

    public BottomBar() => InitializeComponent();

    public void Show(StatusLine messages, LiveUpdates live, TimeProvider clock, string server, string version)
    {
        Server.Text = server;
        Version.Text = FrameTexts.Version(version);
        messages.Said += (text, warning) => ShowMessage(clock.GetLocalNow(), text, warning);
        untilShown = clock.CreateTimer(_ => ShowConnection(live, clock.GetUtcNow()), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        live.StateChanged += () => ShowConnection(live, clock.GetUtcNow());
        ShowConnection(live, clock.GetUtcNow());
    }

    public void Dispose() => untilShown?.Dispose();

    private void ShowMessage(DateTimeOffset when, string text, bool warning)
    {
        MessageTime.Text = when.ToString("HH:mm", CultureInfo.InvariantCulture);
        Message.Text = text;
        // Where there is no room for all of it.
        Message.ToolTip = text;
        Warning.Visibility = warning ? Visibility.Visible : Visibility.Collapsed;
        UIElementAutomationPeer.FromElement(Message)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>A cut is said once it has lasted a while (<see cref="LiveTexts.ShowAfter"/>); until then the bar says what it said before, at the start nothing.</summary>
    private void ShowConnection(LiveUpdates live, DateTimeOffset now)
    {
        if (live.State == LiveConnectionState.Connected)
        {
            Say(FrameTexts.Connected, "FineBrush");
        }
        else if (LiveTexts.ShowsSince(live.State, live.StateSince, now))
        {
            Say(LiveTexts.StatusText(live.State)!, "WarningBrush");
        }

        untilShown!.Change(LiveTexts.UntilShown(live.State, live.StateSince, now) ?? Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        void Say(string words, string colour)
        {
            ConnectionText.Text = words;
            Dot.SetResourceReference(Shape.FillProperty, colour);
            Connection.Visibility = Visibility.Visible;
        }
    }
}
