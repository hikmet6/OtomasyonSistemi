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
        ["icon button"] = new(() => Button("IconButton", Icons.Material.Filled.Close), Light),
        ["button on navy"] = new(() => Button("ButtonOnNavy", "Ali Veli"), Navy),
        ["icon button on navy"] = new(() => Button("IconButtonOnNavy", Icons.Material.Filled.Add), Navy),
        ["text box"] = new(() => new TextBox { Text = "6204 2RS" }, Light),
        ["text box with hint and icon"] = new(() => Hinted(new TextBox(), "Menüde ara", Icons.Material.Filled.Search), Light),
        ["password box"] = new(() => Hinted(new PasswordBox(), "Şifre", icon: null), Light),
        ["password box, filled"] = new(() => Hinted(new PasswordBox { Password = "uydurma" }, "Şifre", icon: null), Light),
        ["check box"] = new(() => new CheckBox { Content = "Beni hatırla" }, Light),
        ["check box, checked"] = new(() => new CheckBox { Content = "Beni hatırla", IsChecked = true }, Light),
        ["choice box"] = new(() => new ComboBox { ItemsSource = new[] { "A4 yazıcı" }, SelectedIndex = 0 }, Light),
        ["choice"] = new(() => new ComboBoxItem { Content = "A4 yazıcı" }, Sheet),
        ["choice, chosen"] = new(() => new ComboBoxItem { Content = "A4 yazıcı", IsSelected = true }, Sheet),
        ["progress bar"] = new(() => new ProgressBar { Value = 40, Width = 100 }, Light) { Quiet = [State.UnderMouse, State.Pressed, State.Keyboard] },
    };

    private static Button Button(string style, string content) => new() { Style = (Style)Themed.Theme[style], Content = content, ToolTip = "Kapat" };

    private static T Hinted<T>(T box, string hint, string? icon)
        where T : Control
    {
        Field.SetHint(box, hint);
        Field.SetIcon(box, icon);
        return box;
    }
}
