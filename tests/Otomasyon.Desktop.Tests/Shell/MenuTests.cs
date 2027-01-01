using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Desktop.Look;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.Tests.Core;
using Otomasyon.Desktop.Tests.Look;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Navigation;

namespace Otomasyon.Desktop.Tests.Shell;

public sealed class MenuTests
{
    /// <summary>The names stand as the screens have them; a few are enough to see that none is left out and none is there that the person may not open.</summary>
    [Fact]
    public Task It_has_the_screens_the_person_may_open_as_the_menu_of_the_web_has_them() => ShellStage.RunAsync(async stage =>
    {
        string[] permissions = [CatalogPermissions.ProductsView, InventoryPermissions.StockView, InventoryPermissions.ReservationsView];
        stage.Server.People["ayse"] = FakeServer.Person("ayse", permissions);
        var view = await stage.OpenAsync();

        var groups = ScreenCatalog.Groups(permissions.Contains);
        Assert.Equal(["Stok", "Müşteri", "Tanımlar", "Sistem"], Groups(view).Select(NameOf));
        Assert.Equal(groups.Select(group => ScreenCatalog.GroupTitle(group.Group)), Groups(view).Select(NameOf));
        Assert.Equal(groups.Select(group => group.Entries.Select(entry => entry.Title)), Groups(view).Select(group => group.Items.Cast<TreeViewItem>().Select(NameOf)));
        Assert.Contains("Raf İçeriği", Groups(view)[0].Items.Cast<TreeViewItem>().Select(NameOf));
        Assert.All(Groups(view), group => Assert.True(group.IsExpanded));

        foreach (var (group, row) in groups.Zip(Groups(view)))
        {
            var colour = Themed.Brush($"{group.Group}Brush");
            Assert.Equal((ScreenCatalog.GroupIcon(group.Group), colour), PictureOf(row));
            Assert.Equal(group.Entries.Select(entry => (DesktopIcons.For(entry), colour)), row.Items.Cast<TreeViewItem>().Select(PictureOf));
        }
    });

    [Fact]
    public Task After_the_next_sign_in_it_has_the_screens_of_the_permissions_of_then() => ShellStage.RunAsync(async stage =>
    {
        stage.Server.People["ayse"] = FakeServer.Person("ayse");
        var view = await stage.OpenAsync();
        Assert.Equal(["Bildirimler"], Screens(view).Select(NameOf));

        stage.Core.Workspaces.SwitchUser();
        stage.Server.People["ayse"] = stage.Server.People["ayse"] with { Permissions = [InventoryPermissions.ReservationsView] };
        await stage.SignInAsync("ayse");
        Assert.Contains("Siparişler ve Ayırmalar", Screens(view).Select(NameOf));
    });

    [Fact]
    public Task It_opens_beside_the_rail_the_page_moves_over_and_the_keyboard_is_in_the_search() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var page = stage.PageOf(stage.Core.Workspaces.Front!.Tabs.Home);
        Assert.Equal((false, 64, 1302), (view.Menu.IsVisible, LeftOf(page), page.ActualWidth));
        stage.Asked();

        Hand.Click(view.Rail.Menu);
        Assert.Equal((true, 64, 280, 344, 1022), (view.Menu.IsVisible, LeftOf(view.Menu), view.Menu.ActualWidth, LeftOf(page), page.ActualWidth));
        Assert.True(view.Rail.Menu.PanelOpen);
        Assert.Same(view.Menu.Search, stage.Asked());

        Hand.Click(view.Rail.Menu);
        Assert.Equal((false, 64, false), (view.Menu.IsVisible, LeftOf(page), view.Rail.Menu.PanelOpen));

        double LeftOf(UIElement element) => element.TranslatePoint(default, view).X;
    });

    [Theory]
    [InlineData("SAYIM", "Raf Sayımı", "Sayım Farkları")]
    [InlineData("sayım f", "Sayım Farkları")]
    [InlineData("IÇERIĞI")]
    [InlineData("İÇERİĞİ", "Raf İçeriği")]
    [InlineData("  ikmal ", "İkmal Önerisi")]
    // All of them: the search of the pages stops after the first five.
    [InlineData("raf", "Raf Sorgula", "Raf Sayımı", "Raf İçeriği", "Raf Taşı / Düzelt", "Raflama Listeleri", "Rafa Geri Al", "Raflar")]
    public Task Typing_leaves_the_screens_with_that_in_their_name(string typed, params string[] left) => ShellStage.RunAsync(async stage =>
    {
        var view = await OpenAllAsync(stage);

        view.Menu.Search.Text = typed;
        stage.Settle();
        Assert.Equal(left, Seen(view));
        Assert.Equal(left.Length == 0, view.Menu.Nothing.IsVisible);
        // Nothing of a group is left without a screen in it.
        Assert.All(Groups(view), group => Assert.Equal(group.Items.Cast<TreeViewItem>().Any(row => row.Visibility == Visibility.Visible), group.IsVisible));
    });

    [Fact]
    public Task The_groups_are_as_the_person_left_them_whatever_was_looked_for_meanwhile() => ShellStage.RunAsync(async stage =>
    {
        var view = await OpenAllAsync(stage);
        Groups(view)[0].IsExpanded = false;
        stage.Settle();
        Assert.DoesNotContain("Ürün Ara", Seen(view));

        // What is found is seen although its group was closed.
        view.Menu.Search.Text = "ürün ara";
        stage.Settle();
        Assert.Equal(["Ürün Ara"], Seen(view));
        view.Menu.Search.Text = "ürün";
        view.Menu.Search.Text = "";
        stage.Settle();
        Assert.Equal([false, true, true, true, true, true], Groups(view).Select(group => group.IsExpanded));
        Assert.All(Groups(view), group => Assert.True(group.IsVisible));

        // Opened the next time it asks for nothing, and the groups still are as they were.
        view.Menu.Search.Text = "ürün";
        Hand.Click(view.Rail.Menu);
        Hand.Click(view.Rail.Menu);
        Assert.Equal("", view.Menu.Search.Text);
        Assert.Equal([false, true, true, true, true, true], Groups(view).Select(group => group.IsExpanded));
    });

    [Fact]
    public Task Enter_in_the_search_takes_the_only_screen_or_the_marked_one() => ShellStage.RunAsync(async stage =>
    {
        var view = await OpenAllAsync(stage);
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        var search = view.Menu.Search;

        // Of several none is meant as long as none is marked.
        search.Text = "sayım";
        Hand.Press(Key.Enter, search);
        Assert.Equal((1, true), (tabs.All.Count, view.Menu.IsVisible));

        Hand.Press(Key.Down, search);
        Assert.Equal("Raf Sayımı", Marked(view));
        Hand.Press(Key.Down, search);
        Assert.Equal("Sayım Farkları", Marked(view));
        // Round the list, as in the search of the pages.
        Hand.Press(Key.Down, search);
        Assert.Equal("Raf Sayımı", Marked(view));
        Hand.Press(Key.Up, search);
        Hand.Press(Key.Enter, search);
        Assert.Equal(("/sayim/farklar", false), (tabs.Active.Address, view.Menu.IsVisible));
        Assert.NotEqual(0, stage.PageOf(tabs.Active).Focused);

        Hand.Click(view.Rail.Menu);
        Assert.Null(Marked(view));
        search.Text = "raf sorgu";
        Hand.Press(Key.Enter, search);
        Assert.Equal(("/raf-sorgula", false), (tabs.Active.Address, view.Menu.IsVisible));
    });

    [Fact]
    public Task The_mark_goes_when_its_screen_does() => ShellStage.RunAsync(async stage =>
    {
        var view = await OpenAllAsync(stage);
        view.Menu.Search.Text = "sayım";
        Hand.Press(Key.Down, view.Menu.Search);
        view.Menu.Search.Text = "sayım f";
        Assert.Null(Marked(view));
        view.Menu.Search.Text = "bu yok";
        Hand.Press(Key.Down, view.Menu.Search);
        Hand.Press(Key.Enter, view.Menu.Search);
        Assert.Equal((null, 1), (Marked(view), stage.Core.Workspaces.Front!.Tabs.All.Count));
    });

    [Fact]
    public Task A_click_on_a_screen_opens_it_and_closes_the_menu_and_the_middle_button_opens_it_behind() => ShellStage.RunAsync(async stage =>
    {
        var view = await OpenAllAsync(stage);
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        var (orders, stock) = (WordsOf(view, "Siparişler ve Ayırmalar"), WordsOf(view, "Stok Durumu"));

        Hand.MiddleClick(orders);
        Assert.Equal(("/siparisler", tabs.Home, true), (tabs.All[1].Address, tabs.Active, view.Menu.IsVisible));
        // Each time another tab.
        Hand.MiddleClick(orders);
        Assert.Equal((3, tabs.Home), (tabs.All.Count, tabs.Active));

        // Whoever lets go elsewhere has thought better of it.
        Hand.Mouse(stock, orders);
        Assert.Equal((3, true), (tabs.All.Count, view.Menu.IsVisible));
        Hand.Mouse(stock, stock, MouseButton.Right);
        Assert.Equal((3, true), (tabs.All.Count, view.Menu.IsVisible));

        // The tab that shows the screen already comes to the front.
        Hand.Mouse(orders, orders);
        Assert.Equal((3, tabs.All[1], false), (tabs.All.Count, tabs.Active, view.Menu.IsVisible));
        Assert.NotEqual(0, stage.PageOf(tabs.All[1]).Focused);
    });

    [Theory]
    [InlineData(MouseButton.Left, ModifierKeys.None, false)]
    [InlineData(MouseButton.Left, ModifierKeys.Shift, false)]
    [InlineData(MouseButton.Left, ModifierKeys.Control, true)]
    [InlineData(MouseButton.Left, ModifierKeys.Control | ModifierKeys.Shift, true)]
    [InlineData(MouseButton.Middle, ModifierKeys.None, true)]
    public void With_the_middle_button_or_with_Ctrl_a_tab_opens_behind(MouseButton button, ModifierKeys held, bool behind) =>
        Assert.Equal(behind, MenuPanel.OpensBehind(button, held));

    [Fact]
    public Task From_the_search_the_keyboard_comes_to_a_row_of_the_tree_and_not_to_the_tree_as_a_whole() => ShellStage.RunAsync(async stage =>
    {
        var view = await OpenAllAsync(stage);
        stage.Asked();

        Hand.Give(view.Menu.Tree);
        Assert.Same(Groups(view)[0], stage.Asked());
        view.Menu.Search.Text = "müşteri";
        Hand.Give(view.Menu.Tree);
        Assert.Same(Groups(view).First(group => group.IsVisible), stage.Asked());
        Hand.Press(Key.Down, view.Menu.Search);
        Hand.Give(view.Menu.Tree);
        Assert.Same(view.Menu.Tree.SelectedItem, stage.Asked());
    });

    [Fact]
    public Task The_keys_do_in_the_tree_what_the_mouse_does() => ShellStage.RunAsync(async stage =>
    {
        var view = await OpenAllAsync(stage);
        var tabs = stage.Core.Workspaces.Front!.Tabs;

        Hand.Press(Key.Enter, Groups(view)[0]);
        Assert.False(Groups(view)[0].IsExpanded);
        Hand.Press(Key.Space, Groups(view)[0]);
        Assert.True(Groups(view)[0].IsExpanded);
        Assert.Equal((1, true), (tabs.All.Count, view.Menu.IsVisible));

        Hand.Press(Key.Space, RowOf(view, "Stok Durumu"));
        Assert.Equal(("/stok-durumu", false), (tabs.Active.Address, view.Menu.IsVisible));
        Hand.Click(view.Rail.Menu);
        Hand.Press(Key.Enter, RowOf(view, "Hareket Geçmişi"));
        Assert.Equal(("/hareketler", false), (tabs.Active.Address, view.Menu.IsVisible));
    });

    [Fact]
    public Task Escape_closes_it_and_the_keyboard_goes_back_to_where_it_was() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var page = stage.PageOf(stage.Core.Workspaces.Front!.Tabs.Home);

        // From the rail with the keyboard.
        view.ToggleMenu(fromKeyboard: true);
        stage.Settle();
        var before = page.Focused;
        stage.Asked();
        Hand.Press(Key.Escape, view.Menu.Search);
        Assert.Equal((false, before), (view.Menu.IsVisible, page.Focused));
        Assert.Same(view.Rail.Menu, stage.Asked());

        // With the mouse it was in the page.
        Hand.Click(view.Rail.Menu);
        Hand.Press(Key.Escape, Groups(view)[0]);
        Assert.Equal((false, before + 1), (view.Menu.IsVisible, page.Focused));

        // Whoever went back to the rail meanwhile gets rid of it too.
        Hand.Click(view.Rail.Menu);
        Hand.Press(Key.Escape, view.Rail.Tasks);
        Assert.False(view.Menu.IsVisible);
    });

    /// <summary>A page closes its own small windows with Escape. WPF hears that key from the page as well, and it is not the menu's then.</summary>
    [Fact]
    public Task Escape_in_the_page_leaves_it_open() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        Hand.Click(view.Rail.Menu);
        Hand.Press(Key.Escape, stage.PageOf(stage.Core.Workspaces.Front!.Tabs.Home));
        Assert.True(view.Menu.IsVisible);
    });

    [Fact]
    public Task Without_room_for_one_more_tab_it_stays_open_and_the_bar_says_why() => ShellStage.RunAsync(async stage =>
    {
        var view = await OpenAllAsync(stage);
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        while (tabs.All.Count < WorkspaceTabs.Most)
        {
            tabs.OpenEmpty();
        }

        var row = WordsOf(view, "Stok Durumu");
        Hand.Mouse(row, row);
        Assert.Equal((DesktopTexts.TooManyTabs, true), (view.Bottom.Message.Text, view.Menu.IsVisible));
        Hand.MiddleClick(row);
        Assert.Equal(WorkspaceTabs.Most, tabs.All.Count);
    });

    [Fact]
    public Task A_workspace_that_was_locked_comes_back_with_the_menu_closed() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        Hand.Click(view.Rail.Menu);
        stage.Core.Workspaces.SwitchUser();
        await stage.SignInAsync("ayse");
        stage.Settle();
        Assert.Equal((true, false, false), (view.Rail.IsVisible, view.Menu.IsVisible, view.Rail.Menu.PanelOpen));
    });

    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    public Task Every_name_fits_in_its_row(double scale) => ShellStage.RunAsync(async stage =>
    {
        var view = await OpenAllAsync(stage);
        // In the shortest window, where the list needs its scroll bar.
        foreach (var words in Themed.Parts<TextBlock>(view.Menu))
        {
            words.TextTrimming = TextTrimming.None;
        }

        Themed.Lay((Control)view.Parent, new Size(1024, 640), scale);
        Assert.Empty(Themed.CutOff(view.Menu));
    });

    /// <summary>A row that goes on below is cut by the edge itself and not a little above it. The last one does not stick to the edge.</summary>
    [Fact]
    public Task The_list_goes_down_to_the_edge_and_its_end_stands_clear_of_it() => ShellStage.RunAsync(async stage =>
    {
        var view = await OpenAllAsync(stage);
        var list = Themed.Part<ScrollViewer>(view.Menu.Tree);
        Assert.Equal(view.Menu.ActualHeight, LowerEdgeOf(list));

        list.ScrollToEnd();
        stage.Settle();
        Assert.Equal(view.Menu.ActualHeight - 4, LowerEdgeOf(Screens(view)[^1]));

        double LowerEdgeOf(FrameworkElement element) => element.TranslatePoint(new Point(0, element.ActualHeight), view.Menu).Y;
    });

    /// <summary>The open menu of somebody who may open every screen.</summary>
    private static async Task<WorkspaceView> OpenAllAsync(ShellStage stage)
    {
        var permissions = new HashSet<string>();
        Assert.All(ScreenCatalog.All, screen => Assert.True(screen.Visible(key => permissions.Add(key) || true)));
        stage.Server.People["ayse"] = FakeServer.Person("ayse", [.. permissions]);
        var view = await stage.OpenAsync();
        Assert.Equal(ScreenCatalog.All.Count, Screens(view).Count);
        Hand.Click(view.Rail.Menu);
        return view;
    }

    private static List<TreeViewItem> Groups(WorkspaceView view) => [.. view.Menu.Tree.Items.Cast<TreeViewItem>()];

    private static List<TreeViewItem> Screens(WorkspaceView view) => [.. Groups(view).SelectMany(group => group.Items.Cast<TreeViewItem>())];

    private static IEnumerable<string> Seen(WorkspaceView view) => Screens(view).Where(row => row.IsVisible).Select(NameOf);

    private static string? Marked(WorkspaceView view) => view.Menu.Tree.SelectedItem is TreeViewItem row ? NameOf(row) : null;

    private static TreeViewItem RowOf(WorkspaceView view, string title) => Screens(view).Single(row => NameOf(row) == title);

    private static TextBlock WordsOf(WorkspaceView view, string title) => Themed.Parts<TextBlock>(RowOf(view, title)).Single();

    /// <summary>What a screen reader says, which is what is written there.</summary>
    private static string NameOf(TreeViewItem row)
    {
        var name = AutomationProperties.GetName(row);
        Assert.Equal(name, ((DockPanel)row.Header).Children.OfType<TextBlock>().Single().Text);
        return name;
    }

    private static (string Icon, Brush Colour) PictureOf(TreeViewItem row)
    {
        var icon = ((DockPanel)row.Header).Children.OfType<MaterialIcon>().Single();
        return (icon.Icon!, icon.Foreground);
    }
}
