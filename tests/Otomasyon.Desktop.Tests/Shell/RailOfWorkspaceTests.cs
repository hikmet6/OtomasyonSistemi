using System.Net;
using System.Windows.Automation;
using System.Windows.Media;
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

        // The same one, which the server could not give before.
        content = CompanyLogoTests.Png(30, 10);
        await OpenAgainAsync();
        await ShowsAsync(isLogo: true);

        // Broken behind its head, which is all the server looks at.
        logo = logo with { Hash = new string('c', 64) };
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
    public Task A_logo_that_comes_late_does_not_take_the_place_of_the_one_after_it() => ShellStage.RunAsync(async stage =>
    {
        var hash = new string('a', 64);
        var late = new TaskCompletionSource<HttpResponseMessage?>();
        stage.Server.Answer = (asked, _) => asked.Path == CompanyPath
                ? Task.FromResult<HttpResponseMessage?>(FakeServer.Json(new CompanyDetails("Örnek Rulman", Logo: new(hash, "image/png"))))
            : asked.Path == $"{CompanyPath}/logo/{new string('a', 64)}" ? late.Task
            : Task.FromResult<HttpResponseMessage?>(asked.Path == $"{CompanyPath}/logo/{hash}" ? CompanyLogoTests.Picture(CompanyLogoTests.Png(30, 10)) : null);
        var rail = (await stage.OpenAsync()).Rail;
        await ProgramStage.UntilAsync(() => stage.Server.To($"{CompanyPath}/logo/{hash}").Count == 1, "the question for the first logo");

        hash = new string('b', 64);
        stage.Core.Workspaces.SwitchUser();
        await stage.SignInAsync("ayse");
        await ProgramStage.UntilAsync(() => rail.Logo.Source is not null, "the second logo");

        late.SetResult(CompanyLogoTests.Picture(CompanyLogoTests.Png(50, 10)));
        for (var turn = 0; turn < 20; turn++)
        {
            await stage.SettleAsync();
            await Task.Delay(5);
        }

        Assert.Equal(30, ((BitmapSource)rail.Logo.Source).PixelWidth);
    });

    /// <summary>As a telephone saves a picture: lying, with a word about how it was held. A browser turns it, and so the papers show it upright.</summary>
    [Theory]
    [InlineData(1, 160, 53, false)]
    [InlineData(3, 160, 53, true)]
    [InlineData(6, 53, 160, false)]
    [InlineData(8, 53, 160, true)]
    public Task A_photograph_stands_as_it_was_taken(int orientation, int width, int height, bool isDarkAtTheEnd) => ShellStage.RunAsync(async stage =>
    {
        var content = Photograph((ushort)orientation);
        var hash = new string('a', 64);
        stage.Server.Answer = (asked, _) => Task.FromResult<HttpResponseMessage?>(
            asked.Path == CompanyPath ? FakeServer.Json(new CompanyDetails("Örnek Rulman", Logo: new(hash, "image/jpeg")))
            : asked.Path == $"{CompanyPath}/logo/{hash}" ? CompanyLogoTests.Picture(content)
            : null);
        var rail = (await stage.OpenAsync()).Rail;
        await ProgramStage.UntilAsync(() => rail.Logo.Source is not null, "the logo");

        var drawn = new FormatConvertedBitmap((BitmapSource)rail.Logo.Source, PixelFormats.Gray8, null, 0);
        Assert.Equal((width, height), (drawn.PixelWidth, drawn.PixelHeight));
        var points = new byte[width * height];
        drawn.CopyPixels(points, width, 0);
        Assert.Equal(isDarkAtTheEnd, points[0] > points[^1]);
    });

    /// <summary>600 x 200, its first third dark and the rest light.</summary>
    private static byte[] Photograph(ushort orientation)
    {
        var points = Enumerable.Range(0, 600 * 200).Select(at => (byte)(at % 600 < 200 ? 0 : 255)).ToArray();
        var said = new BitmapMetadata("jpg");
        said.SetQuery("/app1/ifd/{ushort=274}", orientation);
        var encoder = new JpegBitmapEncoder { Frames = { BitmapFrame.Create(BitmapSource.Create(600, 200, 96, 96, PixelFormats.Gray8, null, points, 600), null, said, null) } };
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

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
