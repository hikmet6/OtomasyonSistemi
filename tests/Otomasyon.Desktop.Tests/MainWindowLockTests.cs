using System.Windows.Threading;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Settings;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.Tests.Core;
using Otomasyon.Desktop.Tests.Look;
using Otomasyon.Desktop.Tests.Update;
using Otomasyon.Desktop.Update;

namespace Otomasyon.Desktop.Tests;

/// <summary>
/// A lock ends the question of a page and every wish before it. The code that waits for the answer hears of that over another thread, which may be busy: here
/// it hears of it as late as the test wants. Whatever is wanted after the lock is a wish of its own meanwhile.
/// </summary>
[Collection(HeldBack.Collection)]
public sealed class MainWindowLockTests
{
    [Theory]
    [InlineData("restart")]
    [InlineData("cross")]
    [InlineData("server")]
    public Task What_is_wanted_after_the_lock_is_done_however_late_the_old_question_winds_up(string wish) => ProgramStage.RunAsync(async stage =>
    {
        using var trial = new UpdateTrial();
        stage.Trial = trial;
        MainWindowTests.Healthy(stage);
        var window = Open(stage, out var isClosed);
        var seen = Seen.In(window);
        var page = Unsaved(await stage.SignInAsync("ayse"));
        if (wish != "server")
        {
            // Not there: with everybody signed out by the change of the server, the program would restart for it by itself.
            await ReadyAsync(stage, trial);
        }

        var (title, yes) = wish switch
        {
            "restart" => (UpdateTexts.RestartQuestion, UpdateTexts.Restart),
            "cross" => (ProgramTexts.LeaveQuestion, ProgramTexts.Close),
            _ => (ProgramTexts.ChangeServerQuestion, ProgramTexts.ChangeServer),
        };
        MainWindowLeavingTests.InSettings(stage, "baska-sunucu.ornek", yes);

        // What was wanted before is never the same, so that it would be noticed if it were done.
        Action before = wish == "cross" ? () => seen.Press(UpdateTexts.Restart) : window.Close;
        before();
        await ProgramStage.UntilAsync(() => page.Questions == 1, "the question");
        var old = stage.Workspaces.MayLeaveAsync();
        using var late = HeldBack.From(stage.Workspaces.SwitchUser);

        Action wanted = wish switch
        {
            "restart" => () => seen.Press(UpdateTexts.Restart),
            "cross" => window.Close,
            _ => () => seen.Press("Ayarlar"),
        };
        wanted();

        await ProgramStage.UntilAsync(() => Questions(stage).Count == 1, "the question about the others");
        Assert.Equal(title, Questions(stage).Single()[0]);
        await ProgramStage.UntilAsync(() => wish == "server" ? stage.Core.Settings.Server!.Host == "baska-sunucu.ornek" : isClosed(), "what was wanted");
        Assert.False(old.IsCompleted, "The old question was to wind up after all this.");

        late.LetGo();
        Assert.False(await old);
        LookThread.DoEvents();
        Assert.Equal((1, 1), (page.Questions, Questions(stage).Count));
        Assert.Equal((wish != "server", wish == "server" ? 0 : 1), (isClosed(), stage.PlacesKept));
        Assert.Equal(wish == "restart" ? 1 : 0, trial.Started.Count);
        Assert.Empty(stage.Workspaces.All);
    });

    /// <summary>The end of the old question does not count as the end of the new one: the cross would ask a second time.</summary>
    [Fact]
    public Task The_old_question_winds_up_behind_the_new_one_and_that_stays_one_question() => ProgramStage.RunAsync(async stage =>
    {
        var window = Open(stage, out var isClosed);
        var page = Unsaved(await stage.SignInAsync("ayse"));
        window.Close();
        await ProgramStage.UntilAsync(() => page.Questions == 1, "the question");
        var old = stage.Workspaces.MayLeaveAsync();
        using var late = HeldBack.From(stage.Workspaces.SwitchUser);
        var isOldOver = false;
        stage.InOver = question =>
        {
            late.LetGo();
            LookThread.DoEvents();
            isOldOver = old.IsCompleted;
            window.Close();
            LookThread.DoEvents();
            Seen.In(question).Press(ProgramTexts.Close);
        };

        window.Close();

        await ProgramStage.UntilAsync(isClosed, "the end");
        Assert.True(isOldOver);
        Assert.Equal((1, 1, 1), (page.Questions, stage.Asked.Count, stage.PlacesKept));
    });

    /// <summary>Their page still shows the question, which counts for the new wish then.</summary>
    [Fact]
    public Task Who_comes_back_meanwhile_is_asked_for_the_new_wish() => ProgramStage.RunAsync(async stage =>
    {
        var window = Open(stage, out var isClosed);
        var workspace = await stage.SignInAsync("ayse");
        var (page, tabs) = (Unsaved(workspace), workspace.Tabs);
        var asking = tabs.Active;
        window.Close();
        await ProgramStage.UntilAsync(() => page.Questions == 1, "the question");
        var old = stage.Workspaces.MayLeaveAsync();
        using var late = HeldBack.From(stage.Workspaces.SwitchUser);
        await stage.SignInAsync("ayse");
        tabs.Activate(tabs.Home);

        window.Close();
        await ProgramStage.UntilAsync(() => tabs.Active == asking, "the question of the page");
        Assert.False(old.IsCompleted, "The old question was to wind up after this.");
        late.LetGo();
        Assert.False(await old);
        LookThread.DoEvents();

        // The cross still knows which page asks.
        tabs.Activate(tabs.Home);
        window.Close();
        Assert.Equal((asking, 1, false), (tabs.Active, page.Questions, isClosed()));
        page.Unsaved!.SetResult(true);
        await ProgramStage.UntilAsync(isClosed, "the end");
        Assert.Equal((1, 1), (page.Questions, stage.PlacesKept));
    });

    /// <summary>The window with the question about the others is on its way when the person is locked out: it does not come beside that of the new wish.</summary>
    [Fact]
    public Task A_question_about_the_others_that_was_on_its_way_at_the_lock_does_not_come() => ProgramStage.RunAsync(async stage =>
    {
        var window = Open(stage, out var isClosed);
        await stage.SignInAsync("ayse", tabs: 2);
        await stage.SignInAsync("mehmet", tabs: 2);
        stage.Reply = ProgramTexts.Close;

        window.Close();
        // Between the step that looks for the others and the one that shows the window.
        await Dispatcher.Yield();
        stage.Workspaces.SwitchUser();
        window.Close();

        await ProgramStage.UntilAsync(isClosed, "the end");
        Assert.Equal(
            [ProgramTexts.LeaveQuestion, ProgramTexts.OthersAreLost, "ayse: 2 sekmesi açık", "mehmet: 2 sekmesi açık", "Vazgeç", "Kapat"],
            Assert.Single(stage.Asked));
    });

    /// <summary>The last yes goes through several steps of this thread before anything is done. The lock falls behind each of them in turn.</summary>
    [Theory]
    [InlineData("restart")]
    [InlineData("server")]
    public async Task A_lock_between_the_last_yes_and_the_act_stops_the_act(string wish)
    {
        var step = 0;
        while (await IsLockInTimeAsync(wish, step))
        {
            step++;
        }

        Assert.True(step > 1, "No lock fell between the two.");
    }

    /// <returns>False when the act was done before the lock. Otherwise nothing of it may come any more.</returns>
    private static async Task<bool> IsLockInTimeAsync(string wish, int step)
    {
        var isInTime = false;
        await ProgramStage.RunAsync(async stage =>
        {
            using var trial = new UpdateTrial();
            stage.Trial = trial;
            MainWindowTests.Healthy(stage);
            var seen = Seen.In(Open(stage, out var isClosed));
            await stage.SignInAsync("mehmet", tabs: 2);
            await stage.SignInAsync("ayse");
            if (wish == "restart")
            {
                await ReadyAsync(stage, trial);
            }

            var isOver = false;
            MainWindowLeavingTests.InSettings(stage, "baska-sunucu.ornek", wish == "restart" ? UpdateTexts.Restart : ProgramTexts.ChangeServer);
            var press = stage.InOver!;
            stage.InOver = window =>
            {
                press(window);
                if (window is not SettingsWindow)
                {
                    AfterSteps(step, Lock);
                }
            };
            if (wish == "restart")
            {
                seen.Press(UpdateTexts.Restart);
            }
            else
            {
                MainWindowTests.ChooseSettings(seen);
            }

            await ProgramStage.UntilAsync(() => isOver, "the lock");
            await Task.Delay(50);
            LookThread.DoEvents();

            Assert.Single(Questions(stage));
            if (isInTime)
            {
                Assert.Equal((false, 2), (isClosed(), stage.Workspaces.All.Count));
            }

            Assert.Equal(!isInTime, IsDone());

            bool IsDone() => wish == "restart" ? trial.Started.Count > 0 : stage.Core.Settings.Server != FakeServer.Address;

            void Lock()
            {
                isInTime = !IsDone();
                if (isInTime)
                {
                    stage.Workspaces.SwitchUser();
                }

                isOver = true;
            }
        });
        return isInTime;
    }

    /// <summary>Does it when this thread has ended that many steps, before whatever waits for it then.</summary>
    private static void AfterSteps(int steps, Action act)
    {
        var ui = Dispatcher.CurrentDispatcher;
        if (steps == 0)
        {
            ui.BeginInvoke(DispatcherPriority.Send, act);
            return;
        }

        ui.Hooks.OperationCompleted += Count;

        void Count(object sender, DispatcherHookEventArgs e)
        {
            if (--steps == 0)
            {
                ui.Hooks.OperationCompleted -= Count;
                ui.BeginInvoke(DispatcherPriority.Send, act);
            }
        }
    }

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

    private static async Task ReadyAsync(ProgramStage stage, UpdateTrial trial)
    {
        trial.Offer(UpdateTrial.Newer);
        stage.Updates.Begin();
        await ProgramStage.UntilAsync(() => stage.Updates.ReadyVersion is not null, "the version");
    }

    /// <summary>What was asked, without the settings, which are a window over ours too.</summary>
    private static List<string[]> Questions(ProgramStage stage) => [.. stage.Asked.Where(asked => asked.Contains(ProgramTexts.OthersAreLost))];
}
