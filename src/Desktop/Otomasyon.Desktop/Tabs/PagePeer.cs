using System.Windows;
using System.Windows.Automation.Peers;

namespace Otomasyon.Desktop.Tabs;

/// <summary>
/// The inside of a tab for a screen reader: nothing by itself, one comes to what is in it. Hidden it has nothing in it, or the window of the page, which is there
/// all the time, would be an empty text without a name for each tab.
/// </summary>
internal sealed class PagePeer(FrameworkElement view) : FrameworkElementAutomationPeer(view)
{
    /// <summary>To be called when the view is shown or hidden.</summary>
    public static void Follow(FrameworkElement view) => FromElement(view)?.ResetChildrenCache();

    protected override List<AutomationPeer>? GetChildrenCore() => Owner.IsVisible ? base.GetChildrenCore() : null;

    protected override bool IsControlElementCore() => false;

    protected override bool IsContentElementCore() => false;
}
