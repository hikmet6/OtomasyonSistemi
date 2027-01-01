using System.Windows;
using System.Windows.Automation.Peers;

namespace Otomasyon.Desktop.Look;

internal static class Aloud
{
    /// <summary>
    /// Has a screen reader say words that came up by themselves, while the keyboard is somewhere else. WPF does not do so on its own: their
    /// <c>AutomationProperties.LiveSetting</c> only says how urgent they are, and nobody has asked for them yet when they come for the first time.
    /// </summary>
    public static void SayAloud(this UIElement words)
    {
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
        {
            UIElementAutomationPeer.CreatePeerForElement(words)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }
}
