using System.Windows;
using System.Windows.Controls;
using Otomasyon.Desktop.Look;
using Otomasyon.Desktop.Update;

namespace Otomasyon.Desktop.Settings;

/// <summary>Which version runs, whether it is the server's, and where the log is.</summary>
internal sealed partial class ProgramSection : UserControl
{
    private readonly UpdateWatch updates;

    public ProgramSection(string version, UpdateWatch updates, Action openLog)
    {
        this.updates = updates;
        InitializeComponent();
        Version.Text = ProgramTexts.Version(version);
        // Never switched off: that would take the keyboard from who pressed it. One check at a time is the updates' own rule.
        CheckButton.Click += (_, _) => updates.CheckNow();
        LogButton.Click += (_, _) => openLog();
        updates.Changed += Show;
        Show();
    }

    /// <summary>The window is closed; the program goes on with its checks.</summary>
    public void Leave() => updates.Changed -= Show;

    private void Show()
    {
        var status = updates.Status;
        if (updates.IsChecking && status.State != UpdateState.Downloading)
        {
            Say(ProgramTexts.Asking, NoteKind.Quiet);
        }
        else if (updates.ReadyVersion is { } version)
        {
            Say(
                UpdateTexts.ForReady(version, updates.TriedInVain, status),
                updates.TriedInVain && status.State == UpdateState.Ready ? NoteKind.Warning : UpdateTexts.KindOf(status.State));
        }
        else
        {
            Say(UpdateTexts.For(status), UpdateTexts.KindOf(status.State));
        }

        LastChecked.Text = updates.LastChecked is { } time ? UpdateTexts.LastChecked(time) : "";
        LastChecked.Visibility = updates.LastChecked is null ? Visibility.Collapsed : Visibility.Visible;
        CheckButton.Visibility = status.State == UpdateState.NeverUpdates ? Visibility.Collapsed : Visibility.Visible;

        void Say(string text, NoteKind kind)
        {
            // While a package comes this is called a hundred times and more, and a screen reader would say each of them.
            if (status is { State: UpdateState.Downloading, Percent: > 0 } && Status.Visibility == Visibility.Visible)
            {
                Status.Text = text;
            }
            else if (Status.Text != text)
            {
                Status.Say(text, kind);
            }
        }
    }
}
