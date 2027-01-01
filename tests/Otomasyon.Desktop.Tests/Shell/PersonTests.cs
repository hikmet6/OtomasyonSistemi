using System.Net;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Look;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.Tests.Core;
using Otomasyon.Desktop.Tests.Look;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.Desktop.Tests.Shell;

public sealed class PersonTests
{
    [Fact]
    public Task The_button_has_the_name_of_the_person_as_the_last_sign_in_answered() => ShellStage.RunAsync(async stage =>
    {
        stage.Server.People["ayse"] = FakeServer.Person("ayse") with { FullName = "Ayşe Örnek" };
        var view = await stage.OpenAsync();
        Assert.Equal(("Ayşe Örnek", "Ayşe Örnek", "Ayşe Örnek, kullanıcı menüsü"), Shown());

        stage.Core.Workspaces.SwitchUser();
        stage.Server.People["ayse"] = stage.Server.People["ayse"] with { FullName = "Ayşe Deneme" };
        await stage.SignInAsync("ayse");
        Assert.Equal(("Ayşe Deneme", "Ayşe Deneme", "Ayşe Deneme, kullanıcı menüsü"), Shown());

        (string, object, string) Shown() => (view.Person.Person.Text, view.Person.Opener.ToolTip, AutomationProperties.GetName(view.Person.Opener));
    });

    [Fact]
    public Task Its_menu_says_which_computer_this_is_and_has_the_ways_out() => ShellStage.RunAsync(async stage =>
    {
        // With the sign WPF would take for that of an access key, and leave out.
        CurrentDeviceResponse device = new(Guid.NewGuid(), "MAGAZA_PC_2", Channels.DesktopApp, FakeServer.Branch);
        var answered = new TaskCompletionSource();
        stage.Server.Answer = async (asked, _) =>
        {
            if (asked.Path != "/api/devices/current")
            {
                return null;
            }

            await answered.Task;
            return FakeServer.Json(device);
        };
        var menu = stage.Show(await stage.SignInAsync("ayse")).Person.Menu;
        stage.Settle();
        Assert.Equal(["Kullanıcı değiştir", "Ayarlar", "|", "Çıkış yap"], Rows(menu));

        answered.SetResult();
        await stage.SettleAsync();
        Assert.Equal(["Cihaz: MAGAZA_PC_2 · Masaüstü", "|", "Kullanıcı değiştir", "Ayarlar", "|", "Çıkış yap"], Rows(menu));
        Assert.False(menu.Device.IsEnabled);
    });

    [Fact]
    public Task Another_person_can_have_the_computer_and_this_one_finds_everything_again() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var workspace = stage.Core.Workspaces.Front!;
        workspace.Tabs.OpenNew("/hareketler");

        Hand.Choose(view.Person.Menu.SwitchUser);
        Assert.Equal((LockReason.Switched, null, 2), (workspace.Locked, stage.Core.Workspaces.Front, workspace.Tabs.All.Count));
    });

    [Fact]
    public Task The_settings_are_the_business_of_the_window_around_it() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var asked = 0;
        view.SettingsRequested += () => asked++;
        Hand.Choose(view.Person.Menu.Settings);
        Assert.Equal(1, asked);
    });

    [Fact]
    public Task Signing_out_asks_about_what_was_not_saved_and_the_keyboard_is_where_that_is_answered() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var workspace = stage.Core.Workspaces.Front!;
        var orders = workspace.Tabs.OpenNew("/siparisler")!;
        var page = stage.PageOf(orders).Arrive();
        page.Unsaved = new TaskCompletionSource<bool>();
        workspace.Tabs.Activate(workspace.Tabs.Home);
        stage.Settle();
        var before = stage.PageOf(orders).Focused;

        Hand.Choose(view.Person.Menu.SignOut);
        Assert.Same(orders, workspace.Tabs.Active);
        Assert.NotEqual(before, stage.PageOf(orders).Focused);
        page.Unsaved.SetResult(false);
        await Task.Yield();
        stage.Settle();
        Assert.Equal((workspace, null, 2), (stage.Core.Workspaces.Front, workspace.Locked, workspace.Tabs.All.Count));

        page.Unsaved = null;
        Hand.Choose(view.Person.Menu.SignOut);
        await Task.Yield();
        stage.Settle();
        Assert.Empty(stage.Core.Workspaces.All);
        Assert.Equal(HttpMethod.Post, Assert.Single(stage.Server.To(FakeServer.LogoutPath)).Method);
    });

    /// <summary>The numbers WPF gives are those of the screen, at every scale.</summary>
    [Theory]
    [InlineData(240, 120, -120)]
    [InlineData(180, 240, 60)]
    public void The_menu_ends_where_the_button_ends_and_begins_below_it(double menu, double button, double left)
    {
        var place = Assert.Single(PersonButton.Below(new Size(menu, 150), new Size(button, 28), default));
        Assert.Equal((new Point(left, 28), PopupPrimaryAxis.Horizontal), (place.Point, place.PrimaryAxis));
    }

    [Fact]
    public Task A_long_name_ends_in_dots_and_leaves_the_room_to_the_tabs() => ShellStage.RunAsync(async stage =>
    {
        stage.Server.People["ayse"] = FakeServer.Person("ayse") with { FullName = "Abdurrahman Muhammet Örnekoğulları Karahasanoğlu" };
        var view = stage.Show(await stage.SignInAsync("ayse"), 1024, 640);
        stage.Settle();
        Assert.InRange(view.Person.Opener.ActualWidth, 220, 240);
        Assert.InRange(view.Strip.ActualWidth, 1024 - 64 - 256, 1024 - 64 - 236);
        Assert.Empty(Themed.CutOff(view.Person));
    });

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    public Task The_menus_have_the_look_of_all_menus_and_nothing_in_them_is_cut_off(double scale) => LookThread.RunAsync(() =>
    {
        var person = new PersonMenu { Resources = Themed.Theme };
        person.ShowDevice("Cihaz: Muhasebe odasındaki bilgisayar · Masaüstü");
        foreach (var menu in new ContextMenu[] { person, new TabMenu { Resources = Themed.Theme } })
        {
            Assert.Same(Themed.Theme[typeof(ContextMenu)], menu.Style);
            Themed.Lay(menu, new Size(600, 300), scale);
            Assert.Empty(Themed.CutOff(menu));
            Assert.Equal(menu.Items.OfType<MenuItem>().Count(), Themed.Parts<MaterialIcon>(menu).Count(icon => icon.Name == "Picture"));
        }
    });

    private static List<object> Rows(PersonMenu menu) =>
        [.. menu.Items.Cast<FrameworkElement>().Where(row => row.Visibility == Visibility.Visible).Select(row => row switch
        {
            MenuItem { Header: TextBlock words } => words.Text,
            MenuItem other => other.Header,
            _ => "|",
        })];
}
