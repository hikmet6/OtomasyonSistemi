using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace Otomasyon.Desktop.Look;

/// <summary>How a <see cref="Note"/> is meant.</summary>
public enum NoteKind
{
    Quiet,
    Fine,
    Warning,
    Error,
}

/// <summary>
/// A sentence about what the person has just done: it is being worked on, it went well, it did not. Empty it takes no room. A screen reader says it as
/// soon as it comes, wherever the keyboard is.
/// </summary>
public sealed class Note : TextBlock
{
    public Note()
    {
        TextWrapping = TextWrapping.Wrap;
        LineHeight = 19;
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Assertive);
        Say(null);
    }

    public void Say(string? text, NoteKind kind = NoteKind.Quiet)
    {
        Text = text ?? "";
        Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        SetResourceReference(ForegroundProperty, kind switch
        {
            NoteKind.Fine => "FineBrush",
            NoteKind.Warning => "WarningBrush",
            NoteKind.Error => "ErrorBrush",
            _ => "QuietTextBrush",
        });
        UIElementAutomationPeer.FromElement(this)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
