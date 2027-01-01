using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>A screen reader as WPF has it. That one is listening WPF keeps to itself: it is said by reflection.</summary>
internal static class ScreenReader
{
    /// <summary>It listens while this is done, and not longer: other tests on this thread say something too.</summary>
    public static void Listens(Action what)
    {
        Tell("AddEvent");
        try
        {
            what();
        }
        finally
        {
            Tell("RemoveEvent");
        }
    }

    /// <summary>Whether these words were said to it, of which nobody has asked for anything else.</summary>
    public static bool Heard(UIElement words) => UIElementAutomationPeer.FromElement(words) is not null;

    private static void Tell(string how) => typeof(UIElementAutomationPeer).Assembly.GetType("MS.Internal.Automation.EventMap", throwOnError: true)!
        .GetMethod(how, BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [AutomationElementIdentifiers.LiveRegionChangedEvent.Id]);
}
