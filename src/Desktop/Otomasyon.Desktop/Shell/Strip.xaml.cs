using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Desktop.Look;

namespace Otomasyon.Desktop.Shell;

/// <summary>The tabs of a workspace in their row, and the "+" behind the last.</summary>
internal sealed partial class Strip : UserControl
{
    private readonly Dictionary<WorkspaceTab, TabHeader> headers = [];
    private readonly TabCommand choose;
    private readonly TabCommand close;
    private WorkspaceTabs tabs = null!;

    public Strip()
    {
        choose = new TabCommand(Choose);
        close = new TabCommand(Close);
        InitializeComponent();
        Menu.OpenAgainRequested += OpenAgain;
        Menu.CloseRequested += Close;
        Menu.CloseOthersRequested += CloseOthers;
        // It is a window of its own, which would stay when the workspace is locked below it.
        IsVisibleChanged += (_, _) => Menu.IsOpen = false;
    }

    /// <summary>The person has used it, and the keyboard belongs into the page that is in front now.</summary>
    public event Action? Used;

    /// <summary>The menu of the right mouse button.</summary>
    internal TabMenu Menu { get; } = new();

    public void Show(WorkspaceTabs shown)
    {
        tabs = shown;
        tabs.Follow(Add, Remove);
        tabs.PropertyChanged += (_, _) => ShowActive();
        ShowActive();
    }

    /// <summary>What a tab shows in place of its icon.</summary>
    public void Mark(WorkspaceTab tab, TabMark mark) => headers[tab].Mark = mark;

    private void Add(WorkspaceTab tab)
    {
        var header = new TabHeader { CanClose = !tab.IsPinned, CommandParameter = tab, Command = choose, CloseCommand = close, ContextMenu = Menu };
        header.SetBinding(TabHeader.TitleProperty, new Binding(nameof(tab.Title)) { Source = tab });
        header.SetBinding(TabHeader.IconProperty, new Binding(nameof(tab.Icon)) { Source = tab });
        header.MouseDown += (_, press) =>
        {
            if (press.ChangedButton == MouseButton.Middle)
            {
                press.Handled = true;
                Close(tab);
            }
        };
        header.ContextMenuOpening += (_, _) => Menu.For(tab, tabs.All);
        headers.Add(tab, header);
        // Before the "+", so that the keyboard too comes to the tabs first.
        Row.Children.Insert(Row.Children.IndexOf(Plus), header);
    }

    private void Remove(WorkspaceTab tab)
    {
        headers.Remove(tab, out var header);
        Row.Children.Remove(header);
    }

    private void ShowActive()
    {
        foreach (var (tab, header) in headers)
        {
            header.IsSelected = tab == tabs.Active;
        }
    }

    private void Choose(WorkspaceTab tab)
    {
        tabs.Activate(tab);
        Used?.Invoke();
    }

    private void OpenAgain(WorkspaceTab tab)
    {
        tabs.OpenNew(tab.Address);
        Used?.Invoke();
    }

    private void Close(WorkspaceTab tab) => UsedUntil(tabs.CloseAsync(tab));

    private void CloseOthers(WorkspaceTab tab) => UsedUntil(tabs.CloseOthersAsync(tab));

    /// <summary>If a page asks about what was not saved, that is answered in the page; and when all is done the keyboard goes to the one that is in front then.</summary>
    private async void UsedUntil(Task closing)
    {
        Used?.Invoke();
        await closing;
        Used?.Invoke();
    }

    private void OnPlus(object sender, RoutedEventArgs e)
    {
        tabs.OpenEmpty();
        Used?.Invoke();
    }
}
