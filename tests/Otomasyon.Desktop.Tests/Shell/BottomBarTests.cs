using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Desktop.Pages;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.Tests.Core;
using Otomasyon.Desktop.Tests.Look;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Desktop.Tests.Shell;

public sealed class BottomBarTests
{
    [Fact]
    public Task It_says_which_server_and_which_version() => ShellStage.RunAsync(async stage =>
    {
        var bar = (await stage.OpenAsync()).Bottom;
        Assert.Equal(("sunucu.ornek", "Sürüm 1.2.3"), (bar.Server.Text, bar.Version.Text));
        Assert.Equal(("", ""), (bar.MessageTime.Text, bar.Message.Text));
    });

    [Fact]
    public Task The_last_message_stands_there_with_its_time_and_a_warning_with_its_mark() => ShellStage.RunAsync(async stage =>
    {
        var bar = (await stage.OpenAsync()).Bottom;
        // As a service of a page says it.
        await using var page = stage.Core.Workspaces.Front!.TabServices.CreateAsyncScope();
        var line = page.ServiceProvider.GetRequiredService<StatusLine>();

        line.Say("Sığmadı.", warning: true);
        Assert.Equal(($"{stage.Clock.GetLocalNow():HH:mm}", "Sığmadı.", true), (bar.MessageTime.Text, bar.Message.Text, bar.Warning.IsVisible));

        stage.Clock.Advance(TimeSpan.FromMinutes(61));
        line.Say("Kaydedildi: teklif.pdf");
        Assert.Equal(
            ($"{stage.Clock.GetLocalNow():HH:mm}", "Kaydedildi: teklif.pdf", "Kaydedildi: teklif.pdf", false),
            (bar.MessageTime.Text, bar.Message.Text, bar.Message.ToolTip, bar.Warning.IsVisible));
    });

    [Fact]
    public Task What_can_be_done_about_a_message_stands_beside_it_until_the_next_one() => ShellStage.RunAsync(async stage =>
    {
        var bar = (await stage.OpenAsync()).Bottom;
        var line = stage.Core.Workspaces.Front!.TabServices.GetRequiredService<StatusLine>();
        var opened = 0;
        Assert.False(bar.Way.IsVisible);

        line.Say("Kaydedildi: " + new string('a', 300) + ".pdf", way: new("Klasörü aç", () => opened++));
        stage.Settle();
        Assert.Equal((true, "Klasörü aç"), (bar.Way.IsVisible, bar.Way.Content));
        // A long name ends in dots; the button keeps its room, and the bar its height.
        Assert.DoesNotContain(Themed.CutOff(bar), part => part.Contains("Klasörü", StringComparison.Ordinal));
        Assert.Equal(24, bar.ActualHeight);
        Assert.True(bar.Way.ActualWidth > 50, $"{bar.Way.ActualWidth}");
        Hand.Click(bar.Way);
        Assert.Equal(1, opened);

        line.Say("Sığmadı.", warning: true);
        Assert.False(bar.Way.IsVisible);
    });

    /// <summary>A file was saved while the connection is cut, in the smallest window the texts are made for.</summary>
    [Fact]
    public Task The_button_of_a_message_and_a_cut_have_room_beside_each_other() => ShellStage.RunAsync(async stage =>
    {
        var bar = stage.Show(await stage.SignInAsync("ayse"), width: 910, height: 432).Bottom;
        stage.Settle();
        stage.Line.Become(LiveConnectionState.Reconnecting);
        stage.Settle();
        stage.Clock.Advance(LiveTexts.ShowAfter);
        stage.Core.Workspaces.Front!.TabServices.GetRequiredService<StatusLine>().Say("Kaydedildi: " + new string('a', 300) + ".pdf", way: new("Klasörü aç", () => { }));
        stage.Settle();

        Assert.Equal(("Bağlantı kesik", "WarningBrush"), Said(bar));
        Assert.DoesNotContain(Themed.CutOff(bar), part => !part.Contains("aaa", StringComparison.Ordinal));
        FrameworkElement[] row = [bar.Message, bar.Way, bar.Server, bar.Connection, bar.Version];
        var places = row.Select(part => part.TransformToAncestor(bar).TransformBounds(new Rect(part.RenderSize))).ToList();
        Assert.All(places.Zip(places.Skip(1)), pair => Assert.True(pair.First.Right <= pair.Second.Left, $"{pair}"));
        Assert.True(places[0].Width > 300, $"{places[0]}");
        Assert.True(places[^1].Right <= bar.ActualWidth, $"{places[^1]}");
    });

    [Fact]
    public Task A_message_of_one_person_is_not_in_the_bar_of_another() => ShellStage.RunAsync(async stage =>
    {
        var first = await stage.OpenAsync();
        var services = stage.Core.Workspaces.Front!.TabServices;
        var second = await stage.OpenAsync("mehmet");

        services.GetRequiredService<StatusLine>().Say("Kaydedildi: teklif.pdf");
        Assert.Equal(("Kaydedildi: teklif.pdf", ""), (first.Bottom.Message.Text, second.Bottom.Message.Text));
    });

    [Fact]
    public Task The_connection_is_said_once_it_is_there_and_a_cut_only_after_eight_seconds() => ShellStage.RunAsync(async stage =>
    {
        var bar = (await stage.OpenAsync()).Bottom;
        Assert.Equal(("Bağlı", "FineBrush"), Said(bar));

        // A short cut is not worth a word.
        Become(LiveConnectionState.Reconnecting);
        stage.Clock.Advance(TimeSpan.FromSeconds(7.9));
        Assert.Equal(("Bağlı", "FineBrush"), Said(bar));
        Become(LiveConnectionState.Connected);
        stage.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(("Bağlı", "FineBrush"), Said(bar));

        Become(LiveConnectionState.Reconnecting);
        stage.Clock.Advance(TimeSpan.FromSeconds(8));
        Assert.Equal(("Bağlantı kesik", "WarningBrush"), Said(bar));
        // What it means stands behind the short word, which leaves the room to the message.
        Assert.Equal((PageTexts.Cut, PageTexts.Cut), (bar.Connection.ToolTip, AutomationProperties.GetName(bar.ConnectionText)));
        // It tries again and again, and that is no other news.
        Become(LiveConnectionState.Connecting);
        Assert.Equal(("Bağlantı kesik", "WarningBrush"), Said(bar));
        Become(LiveConnectionState.Connected);
        Assert.Equal(("Bağlı", "FineBrush"), Said(bar));
        Assert.Equal((null, "Bağlı"), (bar.Connection.ToolTip, AutomationProperties.GetName(bar.ConnectionText)));

        void Become(LiveConnectionState state)
        {
            stage.Line.Become(state);
            stage.Settle();
        }
    });

    [Fact]
    public Task Until_the_first_connection_the_bar_says_nothing_of_it_unless_it_takes_too_long() => ShellStage.RunAsync(async stage =>
    {
        await stage.Core.Workspaces.SignInAsync("ayse", Desk.Password);
        var bar = stage.Show(stage.Core.Workspaces.Front!).Bottom;
        stage.Settle();
        Assert.Equal(Visibility.Collapsed, bar.Connection.Visibility);

        stage.Clock.Advance(TimeSpan.FromSeconds(8));
        Assert.Equal(("Bağlantı kesik", "WarningBrush"), Said(bar));
    });

    /// <summary>Somebody else worked here for a while.</summary>
    [Fact]
    public Task Back_from_a_lock_it_begins_as_after_the_first_sign_in() => ShellStage.RunAsync(async stage =>
    {
        var bar = (await stage.OpenAsync()).Bottom;
        stage.Core.Workspaces.SwitchUser();
        stage.Clock.Advance(TimeSpan.FromMinutes(5));
        stage.Settle();

        await stage.Core.Workspaces.SignInAsync("ayse", Desk.Password);
        stage.Settle();
        Assert.Equal(Visibility.Collapsed, bar.Connection.Visibility);
        stage.Clock.Advance(TimeSpan.FromSeconds(7.9));
        Assert.Equal(Visibility.Collapsed, bar.Connection.Visibility);
        stage.Clock.Advance(TimeSpan.FromSeconds(0.1));
        Assert.Equal(("Bağlantı kesik", "WarningBrush"), Said(bar));

        stage.Line.Become(LiveConnectionState.Connected);
        stage.Settle();
        Assert.Equal(("Bağlı", "FineBrush"), Said(bar));
    });

    private static (string Words, string Colour) Said(BottomBar bar)
    {
        Assert.Equal(Visibility.Visible, bar.Connection.Visibility);
        var dot = ((SolidColorBrush)bar.Dot.Fill).Color;
        return (bar.ConnectionText.Text, new[] { "FineBrush", "WarningBrush" }.Single(name => Themed.Colour(name) == dot));
    }
}
