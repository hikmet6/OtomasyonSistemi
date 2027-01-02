using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Shapes;
using Otomasyon.Desktop.Look;
using Otomasyon.Desktop.Pages;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Desktop.Shell;

/// <summary>The light bar below the pages: the last message and when it came, and at the right the server, the live connection and the version.</summary>
internal sealed partial class BottomBar : UserControl, IDisposable
{
    private ITimer? untilShown;
    private Action? followConnection;
    private StatusWay? way;

    public BottomBar()
    {
        InitializeComponent();
        Way.Click += (_, _) => way?.Go();
    }

    /// <summary>A locked workspace has no connection, and that is no cut. Opened again, the bar begins as after the first sign-in: with nothing.</summary>
    public bool IsLocked
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            Connection.Visibility = Visibility.Collapsed;
            followConnection?.Invoke();
        }
    }

    public void Show(StatusLine messages, LiveUpdates live, TimeProvider clock, string server, string version)
    {
        Server.Text = server;
        Version.Text = ProgramTexts.Version(version);
        messages.Said += (text, warning, offered) => ShowMessage(clock.GetLocalNow(), text, warning, offered);
        untilShown = clock.CreateTimer(_ => ShowConnection(live, clock.GetUtcNow()), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        followConnection = () => ShowConnection(live, clock.GetUtcNow());
        live.StateChanged += followConnection;
        followConnection();
    }

    public void Dispose() => untilShown?.Dispose();

    private void ShowMessage(DateTimeOffset when, string text, bool warning, StatusWay? offered)
    {
        way = offered;
        Way.Content = offered?.Words;
        Way.Visibility = offered is null ? Visibility.Collapsed : Visibility.Visible;
        MessageTime.Text = when.ToString("HH:mm", CultureInfo.InvariantCulture);
        Message.Text = text;
        // Where there is no room for all of it.
        Message.ToolTip = text;
        Warning.Visibility = warning ? Visibility.Visible : Visibility.Collapsed;
        Message.SayAloud();
    }

    /// <summary>A cut is said once it has lasted a while (<see cref="LiveTexts.ShowAfter"/>); until then the bar says what it said before, at the start nothing.</summary>
    private void ShowConnection(LiveUpdates live, DateTimeOffset now)
    {
        if (IsLocked)
        {
            untilShown!.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            return;
        }

        if (live.State == LiveConnectionState.Connected)
        {
            Say(FrameTexts.Connected, FrameTexts.Connected, null, "FineBrush");
        }
        else if (LiveTexts.ShowsSince(live.State, live.StateSince, now))
        {
            Say(FrameTexts.Cut, PageTexts.Cut, PageTexts.Cut, "WarningBrush");
        }

        untilShown!.Change(LiveTexts.UntilShown(live.State, live.StateSince, now) ?? Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        void Say(string words, string aloud, string? tip, string colour)
        {
            ConnectionText.Text = words;
            AutomationProperties.SetName(ConnectionText, aloud);
            Connection.ToolTip = tip;
            Dot.SetResourceReference(Shape.FillProperty, colour);
            Connection.Visibility = Visibility.Visible;
        }
    }
}
