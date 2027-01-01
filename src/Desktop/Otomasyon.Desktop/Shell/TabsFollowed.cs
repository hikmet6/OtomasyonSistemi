using System.Collections.Specialized;
using Otomasyon.Desktop.Core.Tabs;

namespace Otomasyon.Desktop.Shell;

internal static class TabsFollowed
{
    /// <summary>Tells of every tab: of those there are now, and from then on of each that comes, always as the last, and of each that goes.</summary>
    public static void Follow(this WorkspaceTabs tabs, Action<WorkspaceTab> come, Action<WorkspaceTab> gone)
    {
        foreach (var tab in tabs.All)
        {
            come(tab);
        }

        ((INotifyCollectionChanged)tabs.All).CollectionChanged += (_, change) =>
        {
            foreach (var tab in change.OldItems?.Cast<WorkspaceTab>() ?? [])
            {
                gone(tab);
            }

            foreach (var tab in change.NewItems?.Cast<WorkspaceTab>() ?? [])
            {
                come(tab);
            }
        };
    }
}
