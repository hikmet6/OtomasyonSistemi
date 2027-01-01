using System.Windows.Controls;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Settings;
using Otomasyon.Desktop.Tests.Core;

namespace Otomasyon.Desktop.Tests;

/// <summary>The end: what is asked before, who is signed out, and how long it may take. Nothing of it may hang.</summary>
public sealed class MainWindowLeavingTests
{
    [Fact]
    public Task With_nothing_to_lose_it_closes_without_a_question_and_signs_out() => ProgramStage.RunAsync(async stage =>
    {
        var window = Open(stage, out var isClosed);
        await stage.SignInAsync("ayse");

        window.Close();
        Assert.False(isClosed());
        await ProgramStage.UntilAsync(isClosed, "the end");

        Assert.Empty(stage.Asked);
        Assert.Empty(stage.Server.Sessions);
        Assert.Equal(1, stage.PlacesKept);
    });

    [Theory]
    [InlineData("Vazgeç")]
    [InlineData("Kapat")]
    public Task Of_the_others_with_tabs_it_warns_with_names_and_numbers(string reply) => ProgramStage.RunAsync(async stage =>
    {
        var window = Open(stage, out var isClosed);
        await stage.SignInAsync("ayse", tabs: 3);
        await stage.SignInAsync("fatma");
        await stage.SignInAsync("mehmet", tabs: 2);
        stage.Reply = reply;

        window.Close();
        await ProgramStage.UntilAsync(() => stage.Asked.Count == 1, "the question");

        // Who has only "Ana Sayfa" loses nothing, and the one at work is asked by the own pages.
        Assert.Equal([ProgramTexts.LeaveQuestion, ProgramTexts.OthersAreLost, "ayse: 3 sekmesi açık", "Vazgeç", "Kapat"], stage.Asked.Single());
        if (reply == "Kapat")
        {
            await ProgramStage.UntilAsync(isClosed, "the end");
            Assert.Empty(stage.Server.Sessions);
        }
        else
        {
            await Task.Delay(50);
            Assert.Equal((false, 3, 3), (isClosed(), stage.Workspaces.All.Count, stage.Server.Sessions.Count));
            Assert.Equal("mehmet", stage.Workspaces.Front!.User.UserName);
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task A_page_with_unsaved_changes_is_asked_once_however_often_the_cross_is_pressed(bool mayLeave) => ProgramStage.RunAsync(async stage =>
    {
        var window = Open(stage, out var isClosed);
        var page = Unsaved(await stage.SignInAsync("ayse"));

        window.Close();
        window.Close();
        await ProgramStage.UntilAsync(() => page.Questions > 0, "the question");
        window.Close();
        await Task.Delay(50);
        Assert.Equal((1, false), (page.Questions, isClosed()));
        page.Unsaved!.SetResult(mayLeave);

        if (mayLeave)
        {
            await ProgramStage.UntilAsync(isClosed, "the end");
            return;
        }

        await Task.Delay(50);
        Assert.False(isClosed());
        Assert.Single(stage.Workspaces.All);

        // And the next time it is asked again.
        page.Unsaved = new();
        await ProgramStage.UntilAsync(
            () =>
            {
                window.Close();
                return page.Questions == 2;
            },
            "the second question");
    });

    /// <summary>The person has gone to another tab without answering: the cross would do nothing any more that they see.</summary>
    [Fact]
    public Task Pressed_again_it_brings_the_question_of_a_page_to_the_front() => ProgramStage.RunAsync(async stage =>
    {
        var window = Open(stage, out var isClosed);
        var tabs = (await stage.SignInAsync("ayse")).Tabs;
        var page = Unsaved(stage.Workspaces.Front!);
        var asking = tabs.Active;
        window.Close();
        await ProgramStage.UntilAsync(() => page.Questions > 0, "the question");

        tabs.Activate(tabs.Home);
        window.Close();

        Assert.Equal((asking, 1, false), (tabs.Active, page.Questions, isClosed()));
        page.Unsaved!.SetResult(true);
        await ProgramStage.UntilAsync(isClosed, "the end");
        Assert.Equal(1, page.Questions);
    });

    /// <summary>The page has its answer then, and asked once more it would ask the person the same again.</summary>
    [Fact]
    public Task Pressed_again_while_it_asks_for_the_others_no_page_asks_a_second_time() => ProgramStage.RunAsync(async stage =>
    {
        var window = Open(stage, out var isClosed);
        await stage.SignInAsync("ayse", tabs: 2);
        var page = Unsaved(await stage.SignInAsync("mehmet"));
        stage.InOver = question =>
        {
            window.Close();
            Look.LookThread.DoEvents();
            Seen.In(question).Press("Kapat");
        };
        window.Close();
        await ProgramStage.UntilAsync(() => page.Questions > 0, "the question");

        page.Unsaved!.SetResult(true);

        await ProgramStage.UntilAsync(isClosed, "the end");
        Assert.Equal((1, 1), (page.Questions, stage.Asked.Count));
    });

    [Fact]
    public Task Pressed_again_while_it_asks_for_the_others_it_is_still_one_question() => ProgramStage.RunAsync(async stage =>
    {
        var window = Open(stage, out var isClosed);
        await stage.SignInAsync("ayse", tabs: 2);
        stage.Workspaces.SwitchUser();
        stage.InOver = question =>
        {
            window.Close();
            Look.LookThread.DoEvents();
            Seen.In(question).Press("Kapat");
        };

        window.Close();

        await ProgramStage.UntilAsync(isClosed, "the end");
        Assert.Single(stage.Asked);
    });

    [Fact]
    public Task A_server_that_does_not_answer_holds_nobody_up_longer_than_three_seconds() => ProgramStage.RunAsync(async stage =>
    {
        var window = Open(stage, out var isClosed);
        var seen = Seen.In(window);
        await stage.SignInAsync("ayse");
        var late = new TaskCompletionSource<HttpResponseMessage?>();
        stage.Server.Answer = (asked, _) =>
            asked.Path == FakeServer.LogoutPath ? late.Task : Task.FromResult<HttpResponseMessage?>(null);

        window.Close();
        await ProgramStage.UntilAsync(() => stage.Server.To(FakeServer.LogoutPath).Count == 1, "the sign-out");
        Assert.Equal([ProgramTexts.Closing, ProgramTexts.ClosingText], seen.Texts);
        Assert.False(window.ComeToFront());
        stage.Clock.Advance(TimeSpan.FromSeconds(2.9));
        await Task.Delay(50);
        Assert.False(isClosed());
        stage.Clock.Advance(TimeSpan.FromSeconds(0.1));

        await ProgramStage.UntilAsync(isClosed, "the end");
        late.SetResult(null);
    });

    /// <summary>As when the browser behind it hangs. It goes with the program.</summary>
    [Fact]
    public Task A_page_that_does_not_end_holds_nobody_up_longer_than_three_seconds() => ProgramStage.RunAsync(async stage =>
    {
        var window = Open(stage, out var isClosed);
        var workspace = await stage.SignInAsync("ayse", tabs: 2);
        var page = stage.Pages[workspace.Tabs.All[1]];
        page.Ending = new();

        window.Close();
        await ProgramStage.UntilAsync(() => page.Closed && stage.Server.Sessions.Count == 0, "the sign-out");
        stage.Clock.Advance(TimeSpan.FromSeconds(2.9));
        await Task.Delay(50);
        Assert.False(isClosed());
        stage.Clock.Advance(TimeSpan.FromSeconds(0.1));

        await ProgramStage.UntilAsync(isClosed, "the end");
    });

    [Fact]
    public Task When_Windows_shuts_down_nobody_is_asked_and_everybody_signed_out() => ProgramStage.RunAsync(async stage =>
    {
        var window = Open(stage, out var isClosed);
        await stage.SignInAsync("ayse", tabs: 3);
        var page = Unsaved(await stage.SignInAsync("mehmet"));

        window.EndNow();

        Assert.Equal((0, 0), (page.Questions, stage.Asked.Count));
        Assert.Empty(stage.Server.Sessions);
        window.Close(); // As WPF does it then.
        Assert.True(isClosed());
        Assert.Equal(1, stage.PlacesKept);
    });

    [Fact]
    public Task When_Windows_shuts_down_a_question_that_is_open_counts_for_nothing() => ProgramStage.RunAsync(async stage =>
    {
        var window = Open(stage, out var isClosed);
        var page = Unsaved(await stage.SignInAsync("ayse"));
        window.Close();
        await ProgramStage.UntilAsync(() => page.Questions == 1, "the question");

        window.EndNow();
        window.Close();

        Assert.True(isClosed());
        Assert.Empty(stage.Server.Sessions);
        page.Unsaved!.TrySetResult(true);
        await Task.Delay(50);
        Assert.Equal(1, stage.PlacesKept);
    });

    [Theory]
    [InlineData("Vazgeç")]
    [InlineData("Değiştir")]
    public Task Another_server_closes_everything_after_the_same_questions(string reply) => ProgramStage.RunAsync(async stage =>
    {
        MainWindowTests.Healthy(stage);
        var seen = Seen.In(Open(stage, out _));
        await stage.SignInAsync("ayse", tabs: 2);
        await stage.SignInAsync("mehmet");
        InSettings(stage, "baska-sunucu.ornek", reply);

        MainWindowTests.ChooseSettings(seen);
        await ProgramStage.UntilAsync(() => stage.Asked.Count == 2, "the question");
        Assert.Equal([ProgramTexts.ChangeServerQuestion, ProgramTexts.OthersAreLost, "ayse: 2 sekmesi açık", "Vazgeç", "Değiştir"], stage.Asked[1]);

        if (reply == "Değiştir")
        {
            await ProgramStage.UntilAsync(() => stage.Core.Settings.Server!.Host == "baska-sunucu.ornek", "the other server");
            Assert.Empty(stage.Workspaces.All);
            Assert.Contains("Adınızı seçin.", seen.Texts);
        }
        else
        {
            await Task.Delay(50);
            Assert.Equal((2, FakeServer.Address), (stage.Workspaces.All.Count, stage.Core.Settings.Server));
            Assert.Contains("Test mehmet", seen.Texts);
        }
    });

    [Fact]
    public Task The_server_that_is_worked_with_already_asks_and_closes_nothing() => ProgramStage.RunAsync(async stage =>
    {
        MainWindowTests.Healthy(stage);
        var seen = Seen.In(Open(stage, out _));
        await stage.SignInAsync("ayse", tabs: 2);
        await stage.SignInAsync("mehmet");
        InSettings(stage, "sunucu.ornek", "Değiştir");

        MainWindowTests.ChooseSettings(seen);
        await ProgramStage.UntilAsync(() => stage.Asked.Count == 1, "the settings");
        await Task.Delay(50);

        Assert.Equal((1, 2), (stage.Asked.Count, stage.Workspaces.All.Count));
    });

    private static MainWindow Open(ProgramStage stage, out Func<bool> isClosed)
    {
        var closed = false;
        var window = stage.MakeWindow();
        window.Closed += (_, _) => closed = true;
        isClosed = () => closed;
        return window;
    }

    private static FakePage Unsaved(Workspace workspace)
    {
        var page = FakePage.Load(workspace.Tabs.OpenNew("/a")!, workspace.TabServices);
        page.Unsaved = new();
        return page;
    }

    /// <summary>The person connects to an address in the settings, which wait for that, and answers what is asked afterwards.</summary>
    private static void InSettings(ProgramStage stage, string address, string reply) => stage.InOver = window =>
    {
        var seen = Seen.In(window);
        if (window is not SettingsWindow)
        {
            seen.Press(reply);
            return;
        }

        var waiting = new System.Windows.Threading.DispatcherFrame();
        window.Closed += (_, _) => waiting.Continue = false;
        seen.The<TextBox>().Text = address;
        seen.Press("Bağlan");
        System.Windows.Threading.Dispatcher.PushFrame(waiting);
    };
}
