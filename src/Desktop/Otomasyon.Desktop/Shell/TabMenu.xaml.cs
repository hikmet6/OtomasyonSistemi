using System.Windows;
using System.Windows.Controls;
using Otomasyon.Desktop.Core.Tabs;

namespace Otomasyon.Desktop.Shell;

/// <summary>What the right mouse button offers on a tab. There is one for all tabs; as it opens it is told for which.</summary>
internal sealed partial class TabMenu : ContextMenu
{
    private WorkspaceTab tab = null!;

    public TabMenu() => InitializeComponent();

    public event Action<WorkspaceTab>? OpenAgainRequested;

    public event Action<WorkspaceTab>? CloseRequested;

    public event Action<WorkspaceTab>? CloseOthersRequested;

    public void For(WorkspaceTab pressed, IEnumerable<WorkspaceTab> all)
    {
        tab = pressed;
        OpenAgain.IsEnabled = !tab.IsDocument;
        Close.IsEnabled = !tab.IsPinned;
        CloseOthers.IsEnabled = all.Any(other => other != tab && !other.IsPinned);
    }

    private void OnOpenAgain(object sender, RoutedEventArgs e) => OpenAgainRequested?.Invoke(tab);

    private void OnClose(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(tab);

    private void OnCloseOthers(object sender, RoutedEventArgs e) => CloseOthersRequested?.Invoke(tab);
}
