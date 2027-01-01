using System.Net;
using System.Windows.Automation;
using System.Windows.Media.Imaging;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.Tests.Core;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Web.Ui.Notifications;

namespace Otomasyon.Desktop.Tests.Shell;

public sealed class RailOfWorkspaceTests
{
    private const string CompanyPath = "/api/company";

    [Theory]
    [InlineData("Örnek Rulman Ltd.", "ÖR")]
    [InlineData("istanbul ışık", "İI")]
    [InlineData("Yılmaz & Oğulları", "YO")]
    [InlineData("  3K   Teknik ", "3T")]
    [InlineData("(Deneme) A.Ş.", "DA")]
    [InlineData("Rulmancı", "RU")]
    [InlineData("iz", "İZ")]
    [InlineData("A", "A")]
    [InlineData("& -", "OT")]
    [InlineData("", "OT")]
    [InlineData(null, "OT")]
    public void The_plate_shows_the_first_letters_of_the_company(string? company, string letters) => Assert.Equal(letters, Rail.LettersOf(company));

    [Fact]
    public Task The_company_is_read_when_the_workspace_opens_and_each_time_it_opens_again() => ShellStage.RunAsync(async stage =>
    {
        var name = "Örnek Rulman";
        stage.Server.Answer = (asked, _) => Task.FromResult<HttpResponseMessage?>(asked.Path == CompanyPath ? FakeServer.Json(new CompanyDetails(name)) : null);

        var rail = (await stage.OpenAsync()).Rail;
        Assert.Equal(("ÖR", "Örnek Rulman"), (rail.Company.Text, rail.Company.ToolTip));
        Assert.Single(stage.Server.To(CompanyPath));

        name = "Başka Kayış";
        stage.Core.Workspaces.SwitchUser();
        await stage.SettleAsync();
        Assert.Single(stage.Server.To(CompanyPath));
        await stage.SignInAsync("ayse");
        await stage.SettleAsync();
        Assert.Equal("BK", rail.Company.Text);
        Assert.Equal(2, stage.Server.To(CompanyPath).Count);
    });

    [Fact]
    public Task The_logo_stands_in_place_of_the_letters_as_soon_as_it_can_be_had() => ShellStage.RunAsync(async stage =>
    {
        var logo = new CompanyLogoInfo(new string('a', 64), "image/png");
        byte[]? content = null;
        stage.Server.Answer = (asked, _) => asked.Path == CompanyPath ? Task.FromResult<HttpResponseMessage?>(FakeServer.Json(new CompanyDetails("Örnek Rulman", Logo: logo)))
            : asked.Path != $"{CompanyPath}/logo/{logo?.Hash}" ? Task.FromResult<HttpResponseMessage?>(null)
            : content is null ? FakeServer.Status(HttpStatusCode.ServiceUnavailable)
            : Task.FromResult<HttpResponseMessage?>(CompanyLogoTests.Picture(content));
        var rail = (await stage.OpenAsync()).Rail;
        await ShowsAsync(isLogo: false);

        // Broken behind its head, which is all the server looks at.
        content = [.. CompanyLogoTests.Png(3000, 1000).Take(60)];
        await OpenAgainAsync();
        await ShowsAsync(isLogo: false);

        logo = logo with { Hash = new string('b', 64) };
        content = CompanyLogoTests.Png(3000, 1000);
        await OpenAgainAsync();
        await ShowsAsync(isLogo: true);
        Assert.Equal((160, 53), (((BitmapSource)rail.Logo.Source).PixelWidth, ((BitmapSource)rail.Logo.Source).PixelHeight));
        Assert.Equal(("Örnek Rulman", "Örnek Rulman"), (rail.Logo.ToolTip, AutomationProperties.GetName(rail.Logo)));

        logo = null;
        await OpenAgainAsync();
        await ShowsAsync(isLogo: false);

        async Task OpenAgainAsync()
        {
            stage.Core.Workspaces.SwitchUser();
            await stage.SignInAsync("ayse");
        }

        async Task ShowsAsync(bool isLogo)
        {
            for (var turn = 0; turn < 20; turn++)
            {
                await stage.SettleAsync();
                await Task.Delay(5);
            }

            Assert.Equal((isLogo, !isLogo), (rail.Logo.IsVisible, rail.Company.IsVisible));
        }
    });

    [Fact]
    public Task It_says_how_much_waits_and_follows_it() => ShellStage.RunAsync(async stage =>
    {
        stage.Server.People["ayse"] = FakeServer.Person("ayse", InventoryPermissions.ReservationsView, InventoryPermissions.StockView, PickListPermissions.Execute);
        stage.Server.Waiting["ayse"] = 3;
        var rail = (await stage.OpenAsync()).Rail;
        Assert.Equal((3, 3), (rail.Notifications.Count, rail.Tasks.Count));
        Assert.Null(rail.Notifications.ToolTip);

        stage.Server.Waiting["ayse"] = 7;
        await stage.Core.Workspaces.Front!.Notifications.RefreshAsync();
        await stage.Core.Workspaces.Front!.Pending.RefreshAsync();
        Assert.Equal((7, 7), (rail.Notifications.Count, rail.Tasks.Count));
    });

    [Fact]
    public Task Notifications_that_cannot_be_read_have_no_number_and_say_so() => ShellStage.RunAsync(async stage =>
    {
        var answer = new TaskCompletionSource();
        stage.Server.Answer = async (asked, _) =>
        {
            if (!asked.Path.StartsWith("/api/notifications", StringComparison.Ordinal))
            {
                return null;
            }

            await answer.Task;
            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        };
        var workspace = await stage.SignInAsync("ayse");
        var rail = stage.Show(workspace).Rail;
        stage.Settle();
        // Before the first answer there is no number either, and nothing is wrong.
        Assert.Equal((null, null), (rail.Notifications.Count, rail.Notifications.ToolTip));

        answer.SetResult();
        await stage.SettleAsync();
        Assert.Equal((null, NotificationTexts.Unreadable), (rail.Notifications.Count, rail.Notifications.ToolTip));

        stage.Server.Answer = null;
        await workspace.Notifications.RefreshAsync();
        Assert.Equal((1, null), (rail.Notifications.Count, rail.Notifications.ToolTip));
    });

    [Fact]
    public Task Its_buttons_bring_their_screen_to_the_front_and_the_keyboard_into_it() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var tabs = stage.Core.Workspaces.Front!.Tabs;

        Hand.Click(view.Rail.Notifications);
        Assert.Equal("/bildirimler", tabs.Active.Address);
        Assert.NotEqual(0, stage.PageOf(tabs.Active).Focused);
        Hand.Click(view.Rail.Tasks);
        Assert.Equal("/gorevler", tabs.Active.Address);
        // No screen of the menu, and still its tab is called from the first moment as the button is.
        Assert.Equal((view.Rail.Tasks.Content, view.Rail.Tasks.Icon), (tabs.Active.Title, tabs.Active.Icon));

        // A second time it is the same tab.
        Hand.Click(view.Rail.Notifications);
        Assert.Equal((tabs.All[1], 3), (tabs.Active, tabs.All.Count));
    });

    [Fact]
    public Task The_time_moves_on_with_each_full_minute() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var rail = view.Rail;
        var now = stage.Clock.GetLocalNow();
        stage.Clock.Advance(now.Date.AddDays(1).AddMinutes(-1).AddSeconds(30) - now.DateTime);
        now = stage.Clock.GetLocalNow();
        Assert.Equal(($"{now:dd}.{now:MM}.{now:yyyy}", "23:59"), (rail.Date.Text, rail.Time.Text));

        stage.Clock.Advance(TimeSpan.FromSeconds(29));
        Assert.Equal("23:59", rail.Time.Text);
        stage.Clock.Advance(TimeSpan.FromSeconds(1));
        now = stage.Clock.GetLocalNow();
        Assert.Equal(($"{now:dd}.{now:MM}.{now:yyyy}", "00:00"), (rail.Date.Text, rail.Time.Text));
        stage.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal("00:01", rail.Time.Text);

        // Closed, it asks the clock for nothing any more.
        await view.CloseAsync();
        stage.Clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal("00:01", rail.Time.Text);
    });
}
