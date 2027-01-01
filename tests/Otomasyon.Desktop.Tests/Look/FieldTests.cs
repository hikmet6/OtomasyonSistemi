using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using Otomasyon.Desktop.Look;
using Icons = MudBlazor.Icons;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>The hint, the icon and the menu of a text box and of a password box.</summary>
public sealed class FieldTests
{
    [Fact]
    public async Task A_text_box_shows_its_hint_only_while_it_is_empty()
    {
        var seen = await LookThread.RunAsync(() =>
        {
            var box = new TextBox();
            Field.SetHint(box, "Menüde ara");
            return Watch(box, () => box.Text = "sayım", () => box.Text = "");
        });

        Assert.Equal([Visibility.Visible, Visibility.Collapsed, Visibility.Visible], seen);
    }

    [Fact]
    public async Task A_password_box_shows_its_hint_only_while_it_is_empty()
    {
        var seen = await LookThread.RunAsync(() =>
        {
            var box = new PasswordBox();
            Field.SetHint(box, "Şifre");
            return Watch(box, () => box.Password = "uydurma", box.Clear);
        });

        Assert.Equal([Visibility.Visible, Visibility.Collapsed, Visibility.Visible], seen);
    }

    [Fact]
    public async Task A_box_that_was_filled_before_it_got_a_hint_does_not_show_it()
    {
        var empty = await LookThread.RunAsync(() =>
        {
            var box = new TextBox { Text = "sayım" };
            Field.SetHint(box, "Menüde ara");
            return Field.GetIsEmpty(box);
        });

        Assert.False(empty);
    }

    [Fact]
    public async Task An_icon_takes_no_room_where_there_is_none()
    {
        var (without, with) = await LookThread.RunAsync(() =>
        {
            var plain = new TextBox();
            var drawn = new TextBox();
            Field.SetIcon(drawn, MudBlazor.Icons.Material.Filled.Search);
            Themed.Show(plain, drawn);
            return (Themed.Part<MaterialIcon>(plain).Visibility, Themed.Part<MaterialIcon>(drawn).Visibility);
        });

        Assert.Equal((Visibility.Collapsed, Visibility.Visible), (without, with));
    }

    /// <summary>A hint is the only word that says what belongs into the box, so a screen reader must say it too, also when something is in it.</summary>
    [Theory]
    [InlineData(null, "Menüde ara")]
    [InlineData("Ekran adı", "Ekran adı")]
    public async Task The_hint_is_the_name_of_the_box_unless_it_has_one(string? own, string expected)
    {
        var name = await LookThread.RunAsync(() =>
        {
            var box = new TextBox { Text = "sayım" };
            Field.SetHint(box, "Menüde ara");
            if (own is not null)
            {
                System.Windows.Automation.AutomationProperties.SetName(box, own);
            }

            Themed.Show(box);
            return UIElementAutomationPeer.CreatePeerForElement(box).GetName();
        });

        Assert.Equal(expected, name);
    }

    /// <summary>A box that has none shows the grey one of WPF. It is not opened here: it would stand on the screen of whoever works there.</summary>
    [Fact]
    public async Task A_right_click_brings_up_a_menu_of_ours()
    {
        var menus = await LookThread.RunAsync(() => new Control[] { new TextBox(), new PasswordBox() }.Select(Rows).Select(rows => rows.Select(row => (row.Header, row.Icon, row.Command)).ToList()).ToList());

        Assert.All(menus, rows => Assert.Equal(
            [
                ("Kes", Icons.Material.Filled.ContentCut, ApplicationCommands.Cut),
                ("Kopyala", Icons.Material.Filled.ContentCopy, ApplicationCommands.Copy),
                ("Yapıştır", Icons.Material.Filled.ContentPaste, ApplicationCommands.Paste),
            ],
            rows));
    }

    /// <summary>While the menu is open the keyboard is in the menu, and that is where a command goes that is not told where.</summary>
    [Fact]
    public async Task The_menu_works_on_what_it_was_opened_on()
    {
        var right = await LookThread.RunAsync(() =>
        {
            var rows = Rows(new TextBox());
            var menu = (ContextMenu)rows[0].Parent;

            // Whoever asks for the menu first brings it into being. Its rows find out that they stand in it a moment later, in the program before it is drawn.
            LookThread.DoEvents();

            // Not a box: that would look into the clipboard of whoever works there.
            var place = new Border();
            menu.PlacementTarget = place;
            var targets = rows.Select(row => row.CommandTarget).ToList();
            menu.PlacementTarget = null;
            return targets.Select(target => target == place).ToList();
        });

        Assert.Equal([true, true, true], right);
    }

    private static List<MenuItem> Rows(Control box)
    {
        Themed.Show(box);
        return box.ContextMenu is { } menu ? [.. menu.Items.Cast<MenuItem>()] : [];
    }

    /// <summary>Whether the hint is there: at first, and after each thing that is done.</summary>
    private static List<Visibility> Watch(Control box, params Action[] deeds)
    {
        Themed.Show(box);
        var hint = Themed.Part<TextBlock>(box, "Hint");
        List<Visibility> seen = [hint.Visibility];
        foreach (var deed in deeds)
        {
            deed();
            seen.Add(hint.Visibility);
        }

        return seen;
    }
}
