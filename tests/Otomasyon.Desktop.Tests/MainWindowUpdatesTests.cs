using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.SignIn;
using Otomasyon.Desktop.Start;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Tests.Core;
using Otomasyon.Desktop.Tests.SignIn;
using Otomasyon.Desktop.Tests.Update;
using Otomasyon.Desktop.Update;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Desktop.Tests;

/// <summary>A new version on the server, as the person at the window has it. The updater is never started: what it would be told is kept.</summary>
public sealed class MainWindowUpdatesTests
{
    [Fact]
    public Task The_sign_in_says_how_far_the_download_is_and_can_be_used_meanwhile() => RunAsync(async run =>
    {
        var rest = new TaskCompletionSource();
        var package = run.Trial.Offer(UpdateTrial.Newer);
        run.Trial.Server.Before = async (name, answer) =>
        {
            if (name != UpdateTrial.NameOf(UpdateTrial.Newer))
            {
                return false;
            }

            await FeedServer.WriteHeadAsync(answer, "200 OK", $"Content-Length: {package.Length}");
            await answer.WriteAsync(package.AsMemory(0, 600 * 1024));
            await rest.Task;
            await answer.WriteAsync(package.AsMemory(600 * 1024));
            return true;
        };
        run.Open();

        await ProgramStage.UntilAsync(() => run.Seen.Texts.Contains("Yeni sürüm indiriliyor… %40"), "the percentage");
        Assert.DoesNotContain(UpdateTexts.Restart, run.Seen.Buttons);
        run.Seen.The<TextBox>().Text = "ayse";
        run.Seen.The<PasswordBox>().Password = ProgramStage.Password;
        run.Seen.Press("Giriş yap");
        await ProgramStage.UntilAsync(() => run.Stage.Workspaces.Front is not null, "the workspace");
        Assert.False(run.IsOffered);

        rest.SetResult();
        await ProgramStage.UntilAsync(() => run.IsOffered, "the strip");
        await run.StaysAsync();
    });

    [Fact]
    public Task While_nobody_works_it_restarts_by_itself_and_stays_behind_what_the_person_does_elsewhere() => RunAsync(async run =>
    {
        run.Trial.Offer(UpdateTrial.Newer);
        run.Open();

        await ProgramStage.UntilAsync(() => run.IsClosed, "the end");

        var started = Assert.Single(run.Trial.Started);
        Assert.Equal(["--", "--veri", run.Stage.Folder.Path, "--arkada"], started.TakeLast(4));
        Assert.Empty(run.Stage.Asked);
        Assert.Equal(1, run.Stage.PlacesKept);
        Assert.Equal([UpdateTexts.Restarting, UpdateTexts.RestartingText], run.Seen.Texts);
    });

    /// <summary>
    /// Somebody sits before the sign-in and has typed nothing yet, or has closed the settings and is in another program: WPF calls the window active then too.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Only_who_is_in_the_window_has_it_before_them_again_after_the_restart(bool isInFront) => RunAsync(async run =>
    {
        // WPF says so only of a window that is open, and keeps the key to it to itself.
        var key = (DependencyPropertyKey)typeof(Window).GetField("IsActivePropertyKey", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        run.Window.SetValue(key, true);
        run.Stage.IsInFront = isInFront;
        run.Trial.Offer(UpdateTrial.Newer);
        run.Open();

        await ProgramStage.UntilAsync(() => run.IsClosed, "the end");

        Assert.Equal(!isInFront, Assert.Single(run.Trial.Started).Contains("--arkada"));
    });

    /// <summary>Nobody can work there, and the other version may be the one that can.</summary>
    [Fact]
    public Task It_restarts_by_itself_also_where_the_browser_is_missing() => RunAsync(async run =>
    {
        run.Stage.Browser = () => Task.FromException(new WebStartException(TabProblem.RuntimeMissing));
        run.Window.MakeBrowserReady();
        Assert.Single(run.Seen.All<ProblemCard>());
        run.Trial.Offer(UpdateTrial.Newer);
        run.Open();

        await ProgramStage.UntilAsync(() => run.IsClosed, "the end");

        Assert.Single(run.Trial.Started);
    });

    /// <summary>Each of them is somebody in the middle of something. When it is over, and not before, the program restarts.</summary>
    [Theory]
    [InlineData("a password")]
    [InlineData("a name")]
    [InlineData("a chosen name")]
    [InlineData("a computer that waits")]
    [InlineData("a server that was not reached")]
    [InlineData("an address")]
    [InlineData("a workspace")]
    [InlineData("a locked workspace")]
    public Task Never_over_somebodys_work(string work) => RunAsync(async run =>
    {
        var (stage, seen) = (run.Stage, run.Seen);
        run.Updates.Begin(); // The server has nothing new yet.
        Func<Task> end;
        switch (work)
        {
            case "a password":
                seen.The<PasswordBox>().Password = "x";
                end = () => Do(() => seen.The<PasswordBox>().Clear());
                break;
            case "a name":
                seen.The<TextBox>().Text = "a";
                end = () => Do(() => seen.The<TextBox>().Clear());
                break;
            case "a chosen name":
                stage.Core.Settings.Remember("ayse");
                await stage.SignInAsync("ayse");
                await stage.Workspaces.SignOutAsync();
                seen.Press("ayse");
                end = () => Do(() => seen.Press("Geri"));
                break;
            case "a computer that waits":
                stage.Core.Settings.Remember("ayse");
                stage.Server.Answer = (_, _) => SignInViewTests.Device(DeviceStatus.Pending);
                SignIn(seen);
                await ProgramStage.UntilAsync(() => seen.All<WaitingCard>().Count == 1, "the waiting computer");
                end = () => Do(() => seen.Press("Başka kullanıcıyla giriş"));
                break;
            case "a server that was not reached":
            case "an address":
                stage.Core.Settings.Remember("ayse");
                stage.Server.Answer = (_, _) => throw new HttpRequestException("yok");
                SignIn(seen);
                await ProgramStage.UntilAsync(() => seen.Buttons.Contains("Sunucu adresi"), "the answer");
                if (work == "an address")
                {
                    seen.Press("Sunucu adresi");
                }

                end = () => Do(() => seen.Press(work == "an address" ? "Vazgeç" : "Geri"));
                break;
            case "a workspace":
                await stage.SignInAsync("ayse");
                end = () => stage.Workspaces.SignOutAsync();
                break;
            default:
                await stage.SignInAsync("ayse");
                stage.Workspaces.SwitchUser();
                end = () => Do(() => seen.Press("ayse: Çalışma alanını kapat"));
                break;
        }

        await run.ReadyAsync();
        await run.StaysAsync();

        await end();
        await ProgramStage.UntilAsync(() => run.IsClosed, "the restart");
        Assert.Single(run.Trial.Started);

        static Task Do(Action action)
        {
            action();
            return Task.CompletedTask;
        }
    });

    [Fact]
    public Task Not_while_the_settings_are_open() => RunAsync(async run =>
    {
        run.Updates.Begin();
        var wasOpen = false;
        run.Stage.InOver = window =>
        {
            var waiting = new System.Windows.Threading.DispatcherFrame();
            _ = WaitAsync();
            System.Windows.Threading.Dispatcher.PushFrame(waiting);

            async Task WaitAsync()
            {
                await run.ReadyAsync();
                await run.StaysAsync();
                wasOpen = true;
                waiting.Continue = false;
            }
        };

        run.Seen.Press("Ayarlar");

        await ProgramStage.UntilAsync(() => run.IsClosed, "the restart");
        Assert.True(wasOpen);
    });

    /// <summary>The updater may have started the old version again. It would go on for ever.</summary>
    [Fact]
    public Task A_version_that_did_not_come_into_place_waits_on_the_sign_in_for_the_person() => RunAsync(async run =>
    {
        run.Trial.Offer(UpdateTrial.Newer);
        var before = run.Trial.Start();
        await before.CheckAsync();
        Assert.True(before.TryRestart([]));
        run.Trial.Started.Clear();
        run.Open();

        await ProgramStage.UntilAsync(() => run.Seen.Buttons.Contains(UpdateTexts.Restart), "the button");
        const string said = "Yeni sürüm geçen sefer kurulamadı. Bir kez daha deneyebilirsiniz. Yine kurulamazsa yardım eden kişiye günlük dosyaları gerekir.";
        Assert.Contains(said, run.Seen.Texts);
        await run.StaysAsync();

        // At work it is said as well.
        await run.Stage.SignInAsync("ayse");
        Assert.True(run.IsOffered);
        Assert.Contains(said, run.Seen.Texts);

        run.Seen.Press(UpdateTexts.Restart);
        await ProgramStage.UntilAsync(() => run.IsClosed, "the restart");
        Assert.DoesNotContain("--arkada", Assert.Single(run.Trial.Started));
    });

    [Fact]
    public Task At_work_it_is_a_strip_that_goes_with_Sonra_and_comes_back_after_four_hours() => RunAsync(async run =>
    {
        await run.Stage.SignInAsync("ayse");
        run.Open();
        await run.ReadyAsync();
        Assert.Contains(UpdateTexts.Ready, run.Seen.Texts);
        Assert.Equal([UpdateTexts.Restart, UpdateTexts.Later], run.Seen.Buttons.Intersect([UpdateTexts.Restart, UpdateTexts.Later]));

        run.Seen.Press(UpdateTexts.Later);
        Assert.False(run.IsOffered);

        // Each check says again that it is ready, and that is no new offer.
        await run.PassAsync(TimeSpan.FromMinutes(210));
        Assert.False(run.IsOffered);
        await run.PassAsync(TimeSpan.FromMinutes(30));
        Assert.True(run.IsOffered);
        await run.StaysAsync();
    });

    [Fact]
    public Task What_was_put_off_is_offered_again_for_the_next_version_and_to_who_asks() => RunAsync(async run =>
    {
        await run.Stage.SignInAsync("ayse");
        run.Open();
        await run.ReadyAsync();
        run.Seen.Press(UpdateTexts.Later);

        run.Updates.CheckNow();
        await run.CheckedAsync();
        Assert.True(run.IsOffered);

        run.Seen.Press(UpdateTexts.Later);
        run.Trial.Offer(UpdateTrial.Older);
        await run.PassAsync(UpdateWatch.Interval);
        Assert.True(run.IsOffered);
    });

    [Fact]
    public Task The_strip_goes_when_the_server_goes_back_to_the_version_that_runs_here() => RunAsync(async run =>
    {
        await run.Stage.SignInAsync("ayse");
        run.Open();
        await run.ReadyAsync();

        run.Trial.Offer(UpdateTrial.Installed);
        await run.PassAsync(UpdateWatch.Interval);

        Assert.False(run.IsOffered);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task The_restart_asks_what_closing_asks(bool mayLeave) => RunAsync(async run =>
    {
        var stage = run.Stage;
        await stage.SignInAsync("mehmet", tabs: 2);
        var page = Unsaved(await stage.SignInAsync("ayse"));
        run.Open();
        await run.ReadyAsync();
        stage.Reply = mayLeave ? UpdateTexts.Restart : "Vazgeç";

        run.Seen.Press(UpdateTexts.Restart);
        await ProgramStage.UntilAsync(() => page.Questions == 1, "the question of the page");
        // Pressed again it is still one question.
        run.Seen.Press(UpdateTexts.Restart);
        Assert.Empty(run.Trial.Started);
        page.Unsaved!.SetResult(true);
        await ProgramStage.UntilAsync(() => stage.Asked.Count == 1, "the question for the others");

        Assert.Equal([UpdateTexts.RestartQuestion, ProgramTexts.OthersAreLost, "mehmet: 2 sekmesi açık", "Vazgeç", UpdateTexts.Restart], stage.Asked.Single());
        if (mayLeave)
        {
            await ProgramStage.UntilAsync(() => run.IsClosed, "the restart");
            Assert.Equal(["--", "--veri", stage.Folder.Path], Assert.Single(run.Trial.Started).TakeLast(3));
            Assert.Empty(stage.Server.Sessions);
        }
        else
        {
            await run.StaysAsync();
            Assert.Equal((2, 2), (stage.Workspaces.All.Count, stage.Server.Sessions.Count));
            Assert.True(run.IsOffered);
        }
    });

    [Fact]
    public Task Who_stays_at_what_is_not_saved_loses_nothing() => RunAsync(async run =>
    {
        var page = Unsaved(await run.Stage.SignInAsync("ayse"));
        run.Open();
        await run.ReadyAsync();

        run.Seen.Press(UpdateTexts.Restart);
        await ProgramStage.UntilAsync(() => page.Questions == 1, "the question");
        page.Unsaved!.SetResult(false);

        await run.StaysAsync();
        Assert.Single(run.Stage.Server.Sessions);
    });

    /// <summary>It lay there for hours and is not what was compared any more. Nobody is signed out for a restart that brings nothing.</summary>
    [Fact]
    public Task A_package_that_is_damaged_by_then_ends_nothing_and_the_reason_is_said() => RunAsync(async run =>
    {
        var workspace = await run.Stage.SignInAsync("ayse");
        run.Open();
        await run.ReadyAsync();
        File.WriteAllText(run.Trial.Stored(UpdateTrial.Newer), "another program");

        run.Seen.Press(UpdateTexts.Restart);

        var reason = UpdateTexts.For(new UpdateStatus(UpdateState.DamagedPackage));
        await ProgramStage.UntilAsync(() => run.Seen.Texts.Any(text => text.Contains(reason)), "the reason");
        await ProgramStage.UntilAsync(() => !run.IsOffered, "the end of the strip");
        await run.StaysAsync();
        Assert.Null(workspace.Locked);
    });

    /// <summary>A page still asks, and the person changes their mind.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task While_a_page_asks_the_last_wish_counts(bool isRestart) => RunAsync(async run =>
    {
        await run.Stage.SignInAsync("mehmet", tabs: 2);
        var page = Unsaved(await run.Stage.SignInAsync("ayse"));
        run.Open();
        await run.ReadyAsync();
        run.Stage.InOver = window => Seen.In(window).Press(Seen.In(window).Buttons[^1]);
        Action restart = () => run.Seen.Press(UpdateTexts.Restart);
        Action[] wishes = isRestart ? [run.Window.Close, restart] : [restart, run.Window.Close];

        wishes[0]();
        await ProgramStage.UntilAsync(() => page.Questions == 1, "the question");
        wishes[1]();
        page.Unsaved!.SetResult(true);

        await ProgramStage.UntilAsync(() => run.IsClosed, "the end");
        Assert.Equal(1, page.Questions);
        Assert.Equal(isRestart ? UpdateTexts.RestartQuestion : ProgramTexts.LeaveQuestion, Assert.Single(run.Stage.Asked)[0]);
        Assert.Equal(isRestart ? 1 : 0, run.Trial.Started.Count);
    });

    /// <summary>The questions are over with the lock, and with them what was wanted last. What is pressed on the sign-in is a wish of its own.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task A_lock_ends_the_question_and_every_wish_before_it(bool isRestart) => RunAsync(async run =>
    {
        var page = Unsaved(await run.Stage.SignInAsync("ayse"));
        run.Open();
        await run.ReadyAsync();
        run.Stage.InOver = window => Seen.In(window).Press(Seen.In(window).Buttons[^1]);
        Action restart = () => run.Seen.Press(UpdateTexts.Restart);
        var (wanted, other) = isRestart ? (restart, (Action)run.Window.Close) : (run.Window.Close, restart);

        wanted();
        await ProgramStage.UntilAsync(() => page.Questions == 1, "the question");
        other();
        run.Stage.Workspaces.SwitchUser();
        await run.StaysAsync();
        Assert.Empty(run.Stage.Asked);

        wanted();
        await ProgramStage.UntilAsync(() => run.IsClosed, "the end");
        Assert.Equal(1, page.Questions);
        Assert.Equal(isRestart ? UpdateTexts.RestartQuestion : ProgramTexts.LeaveQuestion, Assert.Single(run.Stage.Asked)[0]);
        Assert.Equal(isRestart ? 1 : 0, run.Trial.Started.Count);
    });

    /// <summary>The password goes from the box in the moment the cross is pressed.</summary>
    [Fact]
    public Task A_program_that_is_being_closed_does_not_come_back() => RunAsync(async run =>
    {
        run.Updates.Begin();
        var password = run.Seen.The<PasswordBox>();
        password.Password = "x";
        await run.ReadyAsync();

        password.Clear();
        run.Window.Close();

        await ProgramStage.UntilAsync(() => run.IsClosed, "the end");
        Assert.Empty(run.Trial.Started);
    });

    [Fact]
    public Task When_Windows_shuts_down_meanwhile_no_updater_is_started() => RunAsync(async run =>
    {
        var page = Unsaved(await run.Stage.SignInAsync("ayse"));
        run.Open();
        await run.ReadyAsync();
        run.Seen.Press(UpdateTexts.Restart);
        await ProgramStage.UntilAsync(() => page.Questions == 1, "the question");

        run.Window.EndNow();
        run.Window.Close(); // As WPF does it then.
        page.Unsaved!.TrySetResult(true);

        await Task.Delay(50);
        Assert.True(run.IsClosed);
        Assert.Empty(run.Trial.Started);
    });

    /// <summary>Here no page is there that could say no.</summary>
    [Fact]
    public Task When_Windows_shuts_down_as_the_restart_is_pressed_on_the_sign_in_no_updater_is_started() => RunAsync(async run =>
    {
        run.Updates.Begin();
        run.Seen.The<PasswordBox>().Password = "x";
        await run.ReadyAsync();

        run.Seen.Press(UpdateTexts.Restart);
        run.Window.EndNow();
        run.Window.Close(); // As WPF does it then.

        await Task.Delay(50);
        Assert.True(run.IsClosed);
        Assert.Empty(run.Trial.Started);
    });

    [Fact]
    public Task It_is_checked_at_the_start_every_half_hour_and_after_the_live_connection_was_away() => RunAsync(async run =>
    {
        run.Trial.Offer(UpdateTrial.Installed);
        await run.Stage.SignInAsync("ayse");
        run.Open();
        await run.CheckedAsync();
        Assert.Equal(1, run.Checks);

        run.Stage.Clock.Advance(UpdateWatch.Interval - TimeSpan.FromSeconds(1));
        await run.CheckedAsync();
        Assert.Equal(1, run.Checks);
        await run.PassAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(2, run.Checks);

        var line = run.Stage.Lines[^1];
        line.Become(LiveConnectionState.Reconnecting);
        line.Become(LiveConnectionState.Connecting);
        await Task.Delay(50);
        Assert.Equal(2, run.Checks);
        line.Become(LiveConnectionState.Connected);
        await ProgramStage.UntilAsync(() => run.Checks == 3, "the check after the cut");

        // One cut is one check.
        await run.CheckedAsync();
        line.Become(LiveConnectionState.Connecting);
        line.Become(LiveConnectionState.Connected);
        await Task.Delay(50);
        Assert.Equal(3, run.Checks);

        // Another person in front is no cut.
        await run.CheckedAsync();
        await run.Stage.SignInAsync("mehmet");
        await Task.Delay(50);
        Assert.Equal(3, run.Checks);
    });

    /// <summary>Whoever comes after the one it was offered to, and the sign-in between them.</summary>
    [Fact]
    public Task It_is_offered_to_everybody_who_comes() => RunAsync(async run =>
    {
        await run.Stage.SignInAsync("ayse");
        run.Open();
        await run.ReadyAsync();

        run.Stage.Workspaces.SwitchUser();
        Assert.Contains(UpdateTexts.Ready, run.Seen.Texts);
        Assert.Contains(UpdateTexts.Restart, run.Seen.Buttons);

        await run.Stage.SignInAsync("mehmet");
        Assert.True(run.IsOffered);
        await run.StaysAsync();
    });

    [Fact]
    public Task A_server_that_was_given_just_now_is_asked_at_once() => RunAsync(async run =>
    {
        run.Trial.Offer(UpdateTrial.Installed);
        run.Open();
        await run.CheckedAsync();
        var checks = run.Checks;
        run.Stage.Core.Settings.Remember("ayse");
        run.Stage.Server.Answer = (asked, _) => asked.Path == "/api/health"
            ? Task.FromResult<HttpResponseMessage?>(FakeServer.Json(new { status = "ok" }))
            : throw new HttpRequestException("yok");
        SignIn(run.Seen);
        await ProgramStage.UntilAsync(() => run.Seen.Buttons.Contains("Sunucu adresi"), "the answer");
        run.Seen.Press("Sunucu adresi");
        run.Seen.The<TextBox>().Text = "baska-sunucu.ornek";

        run.Seen.Press("Bağlan");

        await ProgramStage.UntilAsync(() => run.Checks == checks + 1, "the check");
    });

    private static void SignIn(Seen seen)
    {
        seen.The<TextBox>().Text = "ayse";
        seen.The<PasswordBox>().Password = ProgramStage.Password;
        seen.Press("Giriş yap");
    }

    private static FakePage Unsaved(Workspace workspace)
    {
        var page = FakePage.Load(workspace.Tabs.OpenNew("/a")!, workspace.TabServices);
        page.Unsaved = new();
        return page;
    }

    private static Task RunAsync(Func<Run, Task> test) => ProgramStage.RunAsync(async stage =>
    {
        using var trial = new UpdateTrial();
        stage.Trial = trial;
        await test(new Run(stage, trial));
    });

    /// <summary>An installed copy of the program with its window, and the server it has its versions from.</summary>
    private sealed class Run
    {
        public Run(ProgramStage stage, UpdateTrial trial)
        {
            (Stage, Trial) = (stage, trial);
            Window = stage.MakeWindow();
            Window.Closed += (_, _) => IsClosed = true;
            Seen = Seen.In(Window);
        }

        public ProgramStage Stage { get; }

        public UpdateTrial Trial { get; }

        public MainWindow Window { get; }

        public Seen Seen { get; }

        public UpdateWatch Updates => Stage.Updates;

        public bool IsClosed { get; private set; }

        /// <summary>The strip under the tabs of the person at work.</summary>
        public bool IsOffered => Seen.All<UpdateLine>().Count == 1;

        /// <summary>How often the server was asked for its version.</summary>
        public int Checks => Trial.Server.Requests.Count(name => name == "releases.win.json");

        /// <summary>The program has started.</summary>
        public void Open() => Updates.Begin();

        /// <summary>Another version lies ready.</summary>
        public async Task ReadyAsync()
        {
            await CheckedAsync();
            Trial.Offer(UpdateTrial.Newer);
            Updates.Check();
            await ProgramStage.UntilAsync(() => Updates.ReadyVersion is not null, "the version");
        }

        public Task CheckedAsync() => ProgramStage.UntilAsync(() => !Updates.IsChecking, "the end of the check");

        /// <summary>The time goes by, with the checks that fall into it.</summary>
        public async Task PassAsync(TimeSpan time)
        {
            for (var passed = TimeSpan.Zero; passed < time; passed += UpdateWatch.Interval)
            {
                Stage.Clock.Advance(time < UpdateWatch.Interval ? time : UpdateWatch.Interval);
                await CheckedAsync();
            }
        }

        /// <summary>Nothing of the person's is gone, and no updater waits for the end of the program.</summary>
        public async Task StaysAsync()
        {
            await Task.Delay(100);
            Assert.False(IsClosed);
            Assert.Empty(Trial.Started);
        }
    }
}
