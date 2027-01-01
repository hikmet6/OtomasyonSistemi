using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Otomasyon.Desktop.Look;
using Icons = MudBlazor.Icons;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>One of everything the look has, made anew for every test, with the grounds of the window it may stand on.</summary>
internal sealed record Sample(Func<FrameworkElement> Make, params string[] Grounds)
{
    private static readonly string[] Light = ["PageBrush", "WhiteBrush"];
    private static readonly string[] Navy = ["NavyBrush"];
    private static readonly string[] Sheet = ["WhiteBrush"];

    /// <summary>In which states it looks as usual, on purpose.</summary>
    public IReadOnlyList<State> Quiet { get; init; } = [];

    public static IReadOnlyDictionary<string, Sample> All { get; } = new Dictionary<string, Sample>
    {
        ["main button"] = new(() => Button("MainButton", "Giriş yap"), Light),
        ["ordinary button"] = new(() => new Button { Content = "Yeniden dene" }, Light),
        ["quiet button"] = new(() => Button("QuietButton", "Başka kullanıcı"), Light),
        ["button as a row"] = new(() => Button("RowButton", "Ali Veli"), Light),
        ["button as a row, with an icon"] = new(() => RowWithIcon("Ali Veli"), Light),
        ["icon button"] = new(() => Button("IconButton", Icons.Material.Filled.Close), Light),
        ["button on navy"] = new(() => Button("ButtonOnNavy", "Ali Veli"), Navy),
        ["icon button on navy"] = new(() => Button("IconButtonOnNavy", Icons.Material.Filled.Add), Navy),
        ["button of the rail"] = new(() => Rail(panelOpen: null), Navy),
        ["button of the rail, its panel open"] = new(() => Rail(panelOpen: true), Navy) { Quiet = [State.UnderMouse] },
        ["tab"] = new(() => Tab(TabMark.None, chosen: false), Navy),
        ["tab, chosen"] = new(() => Tab(TabMark.None, chosen: true), Navy) { Quiet = [State.UnderMouse, State.Pressed] },
        ["tab, broken"] = new(() => Tab(TabMark.Broken, chosen: false), Navy),
        ["tab, chosen and broken"] = new(() => Tab(TabMark.Broken, chosen: true), Navy) { Quiet = [State.UnderMouse, State.Pressed] },
        ["text box"] = new(() => new TextBox { Text = "6204 2RS" }, Light),
        ["text box with hint and icon"] = new(() => Hinted(new TextBox(), "Menüde ara", Icons.Material.Filled.Search), Light),
        ["password box"] = new(() => Hinted(new PasswordBox(), "Şifre", icon: null), Light),
        ["password box, filled"] = new(() => Hinted(new PasswordBox { Password = "uydurma" }, "Şifre", icon: null), Light),
        ["check box"] = new(() => new CheckBox { Content = "Beni hatırla" }, Light),
        ["check box, checked"] = new(() => new CheckBox { Content = "Beni hatırla", IsChecked = true }, Light),
        ["choice box"] = new(() => new ComboBox { ItemsSource = new[] { "A4 yazıcı" }, SelectedIndex = 0 }, Light),
        ["choice"] = new(() => new ComboBoxItem { Content = "A4 yazıcı" }, Sheet),
        ["choice, chosen"] = new(() => new ComboBoxItem { Content = "A4 yazıcı", IsSelected = true }, Sheet),
        ["row of a list"] = new(() => new ListBoxItem { Content = "Ali Veli" }, Sheet),
        ["row of a list, chosen"] = new(() => new ListBoxItem { Content = "Ali Veli", IsSelected = true }, Sheet) { Quiet = [State.UnderMouse, State.Pressed] },
        ["row of a tree"] = new(() => new TreeViewItem { Header = "Stok Giriş" }, Light),
        ["row of a tree, chosen"] = new(() => new TreeViewItem { Header = "Stok Giriş", IsSelected = true }, Light) { Quiet = [State.UnderMouse, State.Pressed] },
        ["row of a tree with rows below it"] = new(() => new TreeViewItem { Header = "Stok", Items = { "Stok Kartları" } }, Light),
        // The row below it has its place and is not seen: what tells it from a closed one is its own arrow.
        ["row of a tree with rows below it, open"] = new(() => new TreeViewItem { Header = "Stok", Items = { new TreeViewItem { Visibility = Visibility.Hidden } }, IsExpanded = true }, Light),
        ["row of a menu"] = new(() => new MenuItem { Header = "Kapat", Icon = Icons.Material.Filled.Close }, Sheet),
        ["handle of a scroll bar"] = new(() => new Thumb { Width = 10, Height = 40, Style = (Style)Themed.Theme["ScrollHandle"] }, Light) { Quiet = [State.Keyboard, State.SwitchedOff] },
        ["progress bar"] = new(() => new ProgressBar { Value = 40, Width = 100 }, Light) { Quiet = [State.UnderMouse, State.Pressed, State.Keyboard] },
    };

    private static Button Button(string style, string content) => new() { Style = (Style)Themed.Theme[style], Content = content, ToolTip = "Kapat" };

    private static Button RowWithIcon(string name)
    {
        var button = Button("RowButton", "");
        button.Content = new DockPanel { Children = { new MaterialIcon { Width = 18, Icon = Icons.Material.Filled.Person }, new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center } } };
        return button;
    }

    private static RailButton Rail(bool? panelOpen) => new() { Content = "Görevler", Icon = Icons.Material.Filled.Checklist, Count = 12, PanelOpen = panelOpen };

    private static TabHeader Tab(TabMark mark, bool chosen) => new() { Title = "Stok Kartları", Icon = Icons.Material.Filled.Inventory2, Mark = mark, IsSelected = chosen };

    private static T Hinted<T>(T box, string hint, string? icon)
        where T : Control
    {
        Field.SetHint(box, hint);
        Field.SetIcon(box, icon);
        return box;
    }
}
