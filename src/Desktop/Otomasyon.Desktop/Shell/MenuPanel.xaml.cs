using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Desktop.Look;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Navigation;

namespace Otomasyon.Desktop.Shell;

/// <summary>
/// The panel beside the rail with every screen the person may see, in the groups and the order of the web's menu, and a box that finds one by its name. It
/// only says which screen was chosen.
/// </summary>
internal sealed partial class MenuPanel : UserControl
{
    private readonly List<Branch> branches = [];
    private ScreenEntry? pressed;
    private bool filtered;

    public MenuPanel() => InitializeComponent();

    /// <summary>A screen was chosen, and whether its tab is to open behind the one in front.</summary>
    public event Action<ScreenEntry, bool>? Chosen;

    /// <summary>The rows the person can see now, group by group.</summary>
    private List<TreeViewItem> Rows => [.. branches.Where(branch => branch.Row.IsExpanded).SelectMany(branch => branch.Screens).Where(row => row.Visibility == Visibility.Visible)];

    /// <summary>The screens of somebody with these permissions.</summary>
    public void Show(Func<string, bool> has)
    {
        Tree.Items.Clear();
        branches.Clear();
        foreach (var (group, entries) in ScreenCatalog.Groups(has))
        {
            var branch = new Branch(MakeRow(ScreenCatalog.GroupTitle(group), ScreenCatalog.GroupIcon(group), group), [.. entries.Select(MakeRow)]);
            branch.Row.FontWeight = FontWeights.SemiBold;
            // All stand open at first, as on the web.
            branch.Row.IsExpanded = true;
            branch.Screens.ForEach(row => branch.Row.Items.Add(row));
            branches.Add(branch);
            Tree.Items.Add(branch.Row);
        }

        filtered = false;
        Filter();
    }

    /// <summary>As somebody finds it who opens it: without what was looked for the last time. Which groups are open stays as it was left.</summary>
    public void Reset()
    {
        Search.Clear();
        Unmark();
    }

    public void TakeFocus() => Search.Focus();

    /// <summary>As with a link in a browser, and as with the links in the pages.</summary>
    internal static bool OpensBehind(MouseButton button, ModifierKeys held) => button == MouseButton.Middle || held.HasFlag(ModifierKeys.Control);

    private static TreeViewItem MakeRow(ScreenEntry screen)
    {
        var row = MakeRow(screen.Title, DesktopIcons.For(screen), screen.Group);
        row.FontWeight = FontWeights.Normal;
        row.Tag = screen;
        return row;
    }

    private static TreeViewItem MakeRow(string title, string icon, ScreenGroup group)
    {
        var picture = new MaterialIcon { Icon = icon, Width = 18, Margin = new Thickness(0, 0, 8, 0) };
        picture.SetResourceReference(MaterialIcon.ForegroundProperty, $"{group}Brush");
        DockPanel.SetDock(picture, Dock.Left);
        var row = new TreeViewItem { Header = new DockPanel { Children = { picture, new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis } } } };
        AutomationProperties.SetName(row, title);
        return row;
    }

    private static ScreenEntry? ScreenAt(object source)
    {
        var at = source as DependencyObject;
        while (at is not null and not TreeViewItem)
        {
            at = VisualTreeHelper.GetParent(at);
        }

        return (at as TreeViewItem)?.Tag as ScreenEntry;
    }

    /// <summary>Shows what the box asks for. A group with nothing of it goes; the others stand open, and as the person had left them once the box is empty again.</summary>
    private void Filter()
    {
        var wanted = Search.Text.Trim().Length > 0;
        var found = SearchRoute.Matching(Search.Text, branches.SelectMany(branch => branch.Screens).Select(row => (ScreenEntry)row.Tag)).ToHashSet();
        foreach (var branch in branches)
        {
            if (wanted && !filtered)
            {
                branch.WasOpen = branch.Row.IsExpanded;
            }

            branch.Screens.ForEach(row => Show(row, !wanted || found.Contains((ScreenEntry)row.Tag)));
            Show(branch.Row, !wanted || branch.Screens.Exists(row => row.Visibility == Visibility.Visible));
            if (wanted || filtered)
            {
                branch.Row.IsExpanded = wanted || branch.WasOpen;
            }
        }

        filtered = wanted;
        Show(Nothing, wanted && found.Count == 0);
        if (wanted && found.Count == 0)
        {
            Nothing.SayAloud();
        }

        if (Tree.SelectedItem is TreeViewItem marked && !Rows.Contains(marked))
        {
            Unmark();
        }

        static void Show(UIElement element, bool isThere) => element.Visibility = isThere ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Unmark()
    {
        if (Tree.SelectedItem is TreeViewItem marked)
        {
            marked.IsSelected = false;
        }
    }

    private void OnSearch(object sender, TextChangedEventArgs e) => Filter();

    /// <summary>The arrows move the mark in the list while the keyboard stays in the box, as in the search of the pages.</summary>
    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        var rows = Rows;
        switch (e.Key)
        {
            case Key.Down or Key.Up when rows.Count > 0:
                var marked = rows[SearchRoute.MoveActive(rows.FindIndex(row => row.IsSelected), rows.Count, e.Key == Key.Down)];
                marked.IsSelected = true;
                marked.BringIntoView();
                e.Handled = true;
                break;
            case Key.Enter:
                e.Handled = true;
                var chosen = rows.Count == 1 ? rows[0] : rows.Find(row => row.IsSelected);
                if (chosen is not null)
                {
                    Chosen?.Invoke((ScreenEntry)chosen.Tag, false);
                }

                break;
        }
    }

    /// <summary>
    /// While no row is marked WPF gives the keyboard to the tree as a whole, and nobody would see where they are. Out of a row that is the way back with
    /// Shift+Tab: given to a row again, the keyboard would never leave the list.
    /// </summary>
    private void OnTreeFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus != Tree)
        {
            return;
        }

        if (e.OldFocus is TreeViewItem)
        {
            Search.Focus();
        }
        else
        {
            (Tree.SelectedItem as TreeViewItem ?? branches.Find(branch => branch.Row.Visibility == Visibility.Visible)?.Row)?.Focus();
        }
    }

    private void OnTreeKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Space) || e.OriginalSource is not TreeViewItem row)
        {
            return;
        }

        e.Handled = true;
        if (row.Tag is ScreenEntry screen)
        {
            Chosen?.Invoke(screen, false);
        }
        else
        {
            row.IsExpanded = !row.IsExpanded;
        }
    }

    private void OnPress(object sender, MouseButtonEventArgs e) => pressed = ScreenAt(e.OriginalSource);

    /// <summary>Only where it was pressed as well, as on a button: whoever moves away before letting go has thought better of it.</summary>
    private void OnRelease(object sender, MouseButtonEventArgs e)
    {
        if (pressed is { } screen && ScreenAt(e.OriginalSource) == screen && e.ChangedButton is MouseButton.Left or MouseButton.Middle)
        {
            Chosen?.Invoke(screen, OpensBehind(e.ChangedButton, Keyboard.Modifiers));
        }

        pressed = null;
    }

    private sealed class Branch(TreeViewItem row, List<TreeViewItem> screens)
    {
        public TreeViewItem Row { get; } = row;

        /// <summary>Each with its <see cref="ScreenEntry"/> as Tag.</summary>
        public List<TreeViewItem> Screens { get; } = screens;

        /// <summary>Whether the person had it open before something was looked for.</summary>
        public bool WasOpen { get; set; }
    }
}
