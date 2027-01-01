using System.Reflection;
using System.Windows;
using System.Windows.Input;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Tests.Core;

namespace Otomasyon.Desktop.Tests.Shell;

/// <summary>When the keyboard follows what the person does in the frame, and when it leaves them alone. Without it somebody types where they do not look.</summary>
public sealed class KeyboardTests
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task It_follows_only_while_our_window_is_the_one_that_is_worked_in(bool isActive) => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        StandInWindow(view, isActive);

        var page = stage.PageOf(tabs.OpenNew("/siparisler")!);
        stage.Settle();

        Assert.Equal(isActive, page.Focused > 0);
    });

    /// <summary>The card comes where the page was, and the page had the keyboard. Unless the person is in the menu: there they go on.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task A_page_that_breaks_does_not_take_it_from_another_part_of_the_window(bool isElsewhere) => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        view.ToggleMenu(fromKeyboard: false);
        var page = stage.PageOf(stage.Core.Workspaces.Front!.Tabs.Home);
        page.Arrive();
        stage.Settle();
        stage.Asked();

        WhileItIsIn(isElsewhere ? view.Menu.Search : null, () => page.Stand(TabProblem.ProcessEnded));
        stage.Settle();

        Assert.Equal(isElsewhere, stage.Asked() is null);
    });

    /// <summary>Here the page that asks is in front already, so no change of tabs brings the keyboard.</summary>
    [Fact]
    public Task After_sign_out_it_is_in_the_page_that_asks() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var page = stage.PageOf(stage.Core.Workspaces.Front!.Tabs.OpenNew("/siparisler")!);
        page.Arrive().Unsaved = new();
        stage.Settle();
        var before = page.Focused;

        Hand.Choose(view.Person.Menu.SignOut);

        Assert.True(page.Focused > before);
    });

    [Fact]
    public Task It_is_in_the_tab_that_a_page_opens() => ShellStage.RunAsync(async stage =>
    {
        await stage.OpenAsync();
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        stage.PageOf(tabs.Home).Arrive();

        stage.PageOf(tabs.Home).Ask("/siparisler", behind: false);
        stage.Settle();

        Assert.NotEqual(0, stage.PageOf(tabs.All[1]).Focused);
    });

    /// <summary>Tells everything in the view that it stands in this window, which is never opened.</summary>
    private static void StandInWindow(FrameworkElement view, bool isActive)
    {
        var window = new Window();
        window.SetValue((DependencyPropertyKey)typeof(Window).GetField("IsActivePropertyKey", Hidden)!.GetValue(null)!, isActive);
        ((FrameworkElement)view.Parent).SetValue((DependencyProperty)typeof(Window).GetField("IWindowServiceProperty", Hidden)!.GetValue(null)!, window);
        Assert.Same(window, Window.GetWindow(view));
    }

    /// <summary>Without a window nothing gets the keyboard, so WPF is told that it is there. Others work on this thread too: nothing may be awaited meanwhile.</summary>
    private static void WhileItIsIn(IInputElement? element, Action act)
    {
        var field = typeof(KeyboardDevice).GetField("_focus", Hidden)!;
        field.SetValue(Keyboard.PrimaryDevice, element);
        try
        {
            act();
        }
        finally
        {
            field.SetValue(Keyboard.PrimaryDevice, null);
        }
    }
}
