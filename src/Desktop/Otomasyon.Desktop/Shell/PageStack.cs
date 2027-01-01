using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Desktop.Look;
using Otomasyon.Desktop.Tabs;

namespace Otomasyon.Desktop.Shell;

/// <summary>
/// The pages of a workspace, one for each tab and all in the same place. The one of the tab in front is seen, and the others go on behind it.
/// A page that comes to the front is drawn only after a moment. The one before it stays over it so long, or the bare ground would flash in between.
/// </summary>
internal sealed class PageStack : Grid
{
    /// <summary>It is a few hundredths of a second. Nobody waits longer: the computer may be busy, and a page that hangs never comes.</summary>
    internal static readonly TimeSpan DrawLimit = TimeSpan.FromMilliseconds(200);

    private readonly Dictionary<WorkspaceTab, TabPlace> places = [];
    private readonly List<Task> ending = [];
    private WorkspaceTabs tabs = null!;
    private Func<WorkspaceTab, ITabView> open = null!;
    private TimeProvider clock = null!;

    /// <summary>The place with the page the person sees. Its tab may be closed already.</summary>
    private TabPlace? seen;

    public PageStack() => IsVisibleChanged += (_, _) =>
    {
        // Of a locked workspace no page waits for the next one.
        if (seen is not null)
        {
            seen.Stays = IsVisible;
        }
    };

    /// <summary>What the tab is to show in the strip in place of its icon.</summary>
    public event Action<WorkspaceTab, TabMark>? Marked;

    /// <summary>The person did something here after which the keyboard belongs into the page in front.</summary>
    public event Action? Used;

    public void Show(WorkspaceTabs shown, Func<WorkspaceTab, ITabView> openPage, TimeProvider time)
    {
        tabs = shown;
        open = openPage;
        clock = time;
        tabs.Follow(Add, Remove);
        tabs.PropertyChanged += (_, _) => Change();
        Change();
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

        if (seen is { } last)
        {
            seen = null;
            End(last);
        }

        return Task.WhenAll(ending);
    }

    /// <summary>Another tab is in front.</summary>
    private async void Change()
    {
        if (!places.TryGetValue(tabs.Active, out var next) || next == seen)
        {
            return;
        }

        seen?.StandOver();
        try
        {
            await next.SeenAsync().WaitAsync(DrawLimit, clock);
        }
        catch (TimeoutException)
        {
        }

        // The person may have gone on meanwhile, or back.
        if (places.TryGetValue(tabs.Active, out var front) && front == next)
        {
            See(next);
        }
    }

    private void See(TabPlace next)
    {
        if (next == seen)
        {
            return;
        }

        var last = seen;
        seen = next;
        seen.Stays = IsVisible;
        if (last is null)
        {
            return;
        }

        if (places.ContainsValue(last))
        {
            last.Stays = false;
        }
        else
        {
            End(last);
        }
    }

    private void Add(WorkspaceTab tab)
    {
        var view = open(tab);
        view.OpenRequested += link => tabs.OpenNew(link.Address, link.Behind);
        var place = new TabPlace(tab, view);
        place.Marked += (marked, mark) =>
        {
            // Closed, it has no place in the strip any more.
            if (places.ContainsKey(marked))
            {
                Marked?.Invoke(marked, mark);
            }
        };
        place.KeyboardLost += () =>
        {
            // Not that of somebody who is in another part of the window.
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
        if (places.Remove(tab, out var place) && place != seen)
        {
            End(place);
        }
    }

    private void End(TabPlace place)
    {
        Children.Remove(place);
        ending.RemoveAll(task => task.IsCompleted);
        ending.Add(place.CloseAsync());
    }

    private async void Close(WorkspaceTab tab)
    {
        await tabs.CloseAsync(tab);
        Used?.Invoke();
    }
}
