using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Otomasyon.Desktop.Look;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>What the styles of lists, trees and menus do beyond their colours.</summary>
public sealed class RowsTests
{
    [Fact]
    public async Task A_row_of_a_tree_is_as_wide_as_the_tree_however_deep_it_lies()
    {
        var rows = await LookThread.RunAsync(() =>
        {
            var (tree, items) = ThreeDeep();
            return items.Select(item =>
            {
                var row = Themed.Part<Border>(item, "Row");
                var words = Themed.Part<ContentPresenter>(item, "PART_Header");
                return (Left: row.TranslatePoint(default, tree).X, Width: row.ActualWidth, Words: words.TranslatePoint(default, tree).X);
            }).ToList();
        });

        Assert.All(rows, row => Assert.Equal((0, 200), (row.Left, row.Width)));
        Assert.Equal([14, 14], rows.Zip(rows.Skip(1), (above, below) => below.Words - above.Words));
    }

    [Fact]
    public async Task A_row_with_rows_below_it_opens_and_closes_wherever_it_is_pressed()
    {
        var (sizes, open) = await LookThread.RunAsync(() =>
        {
            var (_, items) = ThreeDeep();
            var opener = Themed.Part<ToggleButton>(items[0]);
            var press = (IToggleProvider)new ToggleButtonAutomationPeer(opener);
            var states = new List<bool> { items[0].IsExpanded };
            press.Toggle();
            states.Add(items[0].IsExpanded);
            press.Toggle();
            states.Add(items[0].IsExpanded);
            return ((opener.RenderSize, Themed.Part<Border>(items[0], "Row").RenderSize), states);
        });

        Assert.Equal(sizes.Item1, sizes.Item2);
        Assert.Equal([true, false, true], open);
    }

    /// <summary>A screen reader finds it in the row as a button, and would have nothing to say about it.</summary>
    [Fact]
    public async Task What_opens_and_closes_a_row_has_a_name()
    {
        var name = await LookThread.RunAsync(() => new ToggleButtonAutomationPeer(Themed.Part<ToggleButton>(ThreeDeep().Items[0])).GetName());

        Assert.Equal("Aç ya da kapat", name);
    }

    /// <summary>To WPF everything that stands open below a row is a part of it.</summary>
    [Fact]
    public async Task The_ring_of_the_keyboard_is_around_a_row_and_not_around_the_rows_below_it()
    {
        var (whole, row, ring) = await LookThread.RunAsync(() =>
        {
            var branch = ThreeDeep().Items[0];
            var around = new Control { Style = branch.FocusVisualStyle };
            Themed.Lay(around, branch.RenderSize);
            return (branch.RenderSize, LayoutInformation.GetLayoutSlot(Themed.Part<Border>(branch, "Row")), new Rect(Themed.Part<SharpBorder>(around).TranslatePoint(default, around), Themed.Part<SharpBorder>(around).RenderSize));
        });

        Assert.Equal(3 * row.Height, whole.Height);
        Assert.Equal(row, ring);
    }

    /// <summary>A last one is pressed to be chosen: nothing may lie over it.</summary>
    [Fact]
    public async Task A_row_with_nothing_below_it_is_not_covered()
    {
        var covered = await LookThread.RunAsync(() => Themed.Part<ToggleButton>(ThreeDeep().Items[2]).Visibility);

        Assert.Equal(Visibility.Collapsed, covered);
    }

    [Fact]
    public async Task The_words_of_a_menu_stand_below_each_other_with_and_without_an_icon()
    {
        var lefts = await LookThread.RunAsync(() =>
        {
            var with = new MenuItem { Header = "Kapat", Icon = MudBlazor.Icons.Material.Filled.Close };
            var without = new MenuItem { Header = "Diğerlerini kapat" };
            var stage = Themed.Show(new StackPanel { Children = { with, without } });
            return new[] { with, without }.Select(row => Themed.Parts<TextBlock>(row).Single().TranslatePoint(default, stage).X).ToList();
        });

        Assert.Equal(lefts[0], lefts[1]);
    }

    /// <summary>A name that ends within a letter looks like a whole one, and like that of the other printer.</summary>
    [Theory]
    [InlineData("check box")]
    [InlineData("choice box")]
    [InlineData("choice")]
    [InlineData("row of a list")]
    [InlineData("row of a tree")]
    [InlineData("row of a menu")]
    public async Task Words_there_is_no_room_for_end_in_dots(string name)
    {
        var (cut, trimming) = await LookThread.RunAsync(() =>
        {
            var element = Sample.All[name].Make();
            var stage = Themed.Show(element);
            element.Width = element.ActualWidth - 10;
            stage.UpdateLayout();
            return (Themed.CutOff(element), Themed.Parts<TextBlock>(element).Single().TextTrimming);
        });

        Assert.Empty(cut);
        Assert.Equal(TextTrimming.CharacterEllipsis, trimming);
    }

    /// <summary>Nothing of ours moves, so nothing of it has to ask Windows whether it may. WPF itself would let these fade in for 150 ms.</summary>
    [Fact]
    public async Task What_opens_is_there_at_once()
    {
        var animations = await LookThread.RunAsync(() =>
        {
            var box = new ComboBox();
            var row = new MenuItem();
            Themed.Show(box, row);
            return new[]
            {
                Themed.Theme[SystemParameters.MenuPopupAnimationKey],
                Themed.Theme[SystemParameters.ToolTipPopupAnimationKey],
                ((Popup)box.Template.FindName("PART_Popup", box)).PopupAnimation,
                ((Popup)row.Template.FindName("PART_Popup", row)).PopupAnimation,
            };
        });

        Assert.All(animations, animation => Assert.Equal(PopupAnimation.None, animation));
    }

    [Fact]
    public async Task The_handle_of_a_scroll_bar_can_be_grasped_in_the_longest_list()
    {
        var (handle, shown) = await LookThread.RunAsync(() =>
        {
            var list = new ListBox { Width = 200, Height = 190, ItemsSource = Enumerable.Range(1, 5000) };
            Themed.Show(list);
            var thumb = Themed.Part<Thumb>(list);
            return (thumb.RenderSize, LayoutInformation.GetLayoutSlot(thumb).Size);
        });

        Assert.Equal(new Size(10, 28), handle);
        Assert.Equal(handle, shown);
    }

    /// <summary>A tree that is 200 wide with one row in another, all open.</summary>
    private static (TreeView Tree, List<TreeViewItem> Items) ThreeDeep()
    {
        var third = new TreeViewItem { Header = "Stok Kartları" };
        var second = new TreeViewItem { Header = "Kartlar", Items = { third }, IsExpanded = true };
        var first = new TreeViewItem { Header = "Stok", Items = { second }, IsExpanded = true };
        var tree = new TreeView { Width = 200, Items = { first } };
        Themed.Show(tree);
        return (tree, [first, second, third]);
    }
}
