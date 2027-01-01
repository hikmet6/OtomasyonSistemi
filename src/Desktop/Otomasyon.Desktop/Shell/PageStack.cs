using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Desktop.Look;
using Otomasyon.Desktop.Tabs;

namespace Otomasyon.Desktop.Shell;

/// <summary>The pages of a workspace, one for each tab and all in the same place. The one of the tab in front is seen, and the others go on behind it.</summary>
internal sealed class PageStack : Grid
{
    private readonly Dictionary<WorkspaceTab, TabPlace> places = [];
    private readonly List<Task> ending = [];
    private WorkspaceTabs tabs = null!;
    private Func<WorkspaceTab, ITabView> open = null!;

    /// <summary>What the tab is to show in the strip in place of its icon.</summary>
    public event Action<WorkspaceTab, TabMark>? Marked;

    /// <summary>The person did something here after which the keyboard belongs into the page in front.</summary>
    public event Action? Used;

    public void Show(WorkspaceTabs shown, Func<WorkspaceTab, ITabView> openPage)
    {
        tabs = shown;
        open = openPage;
        tabs.Follow(Add, Remove);
    }

    public void TakeFocus()
    {
        // There is none any more when the workspace was closed meanwhile.
        if (places.TryGetValue(tabs.Active, out var front))
        {
            front.TakeFocus();
        }
    }

    /// <summary>Ends all pages and waits for them.</summary>
    public Task CloseAsync()
    {
        foreach (var tab in places.Keys.ToList())
        {
            Remove(tab);
        }

        return Task.WhenAll(ending);
    }

    private void Add(WorkspaceTab tab)
    {
        var view = open(tab);
        view.OpenRequested += link => tabs.OpenNew(link.Address, link.Behind);
        var place = new TabPlace(tab, view);
        place.Marked += (marked, mark) => Marked?.Invoke(marked, mark);
        place.Reopened += () =>
        {
            // That may have taken seconds. Somebody who went to another part of the window meanwhile types there.
            if (Keyboard.FocusedElement is null or Window || IsKeyboardFocusWithin)
            {
                Used?.Invoke();
            }
        };
        place.CloseRequested += Close;
        places.Add(tab, place);
        Children.Add(place);
        Marked?.Invoke(tab, place.Mark);
    }

    private void Remove(WorkspaceTab tab)
    {
        if (places.Remove(tab, out var place))
        {
            Children.Remove(place);
            ending.RemoveAll(task => task.IsCompleted);
            ending.Add(place.CloseAsync());
        }
    }

    private async void Close(WorkspaceTab tab)
    {
        await tabs.CloseAsync(tab);
        Used?.Invoke();
    }
}
