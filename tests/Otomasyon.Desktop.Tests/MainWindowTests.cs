using System.Windows;
using System.Windows.Controls;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.SignIn;
using Otomasyon.Desktop.Start;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Tests.Core;
using Otomasyon.Desktop.Tests.Shell;
using Otomasyon.Desktop.Tests.SignIn;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.Desktop.Tests;

/// <summary>What the window shows in which state. How it is left: MainWindowLeavingTests.</summary>
public sealed class MainWindowTests
{
    private static readonly Uri OtherServer = new("https://baska-sunucu.ornek/");

    [Fact]
    public Task It_bears_the_name_of_the_program_whatever_is_open() => ProgramStage.RunAsync(async stage =>
    {
        var window = stage.MakeWindow();
        await stage.SignInAsync("ayse", tabs: 2);

        Assert.Equal("Otomasyon", window.Title);
    });

    [Fact]
    public Task Without_a_server_it_asks_for_one_and_offers_no_way_back() => ProgramStage.RunAsync(stage =>
    {
        stage.Core.Settings.Server = null;

        var seen = Seen.In(stage.MakeWindow());

        Assert.Equal([ProgramTexts.ServerAddress, ProgramTexts.ServerText, ProgramTexts.ServerAddress, "Bağlan"], seen.Texts);
        Assert.Equal(["Bağlan"], seen.Buttons);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_server_that_is_ours_is_kept_and_the_sign_in_comes() => ProgramStage.RunAsync(async stage =>
    {
        stage.Core.Settings.Server = null;
        var answer = new TaskCompletionSource<HttpResponseMessage?>();
        stage.Server.Answer = (_, _) => answer.Task;
        var seen = Seen.In(stage.MakeWindow());

        seen.The<TextBox>().Text = "baska-sunucu.ornek";
        seen.Press("Bağlan");
        Assert.Contains(ProgramTexts.Asking, seen.Texts);
        Assert.False(seen.Button("Bağlan").IsEnabled);
        Assert.Null(stage.Core.Settings.Server);
        answer.SetResult(FakeServer.Json(new { status = "ok" }));

        await ProgramStage.UntilAsync(() => seen.Texts.Contains("Giriş yap"), "the sign-in");
        Assert.Equal(OtherServer, stage.Core.Settings.Server);
    });

    [Theory]
    [InlineData("", DesktopTexts.AddressMissing)]
    [InlineData("http://baska-sunucu.ornek", DesktopTexts.HttpElsewhere)]
    [InlineData("baska-sunucu.ornek", DesktopTexts.OtherServer)]
    public Task An_address_that_is_not_our_servers_is_not_kept_and_the_reason_is_said(string typed, string reason) => ProgramStage.RunAsync(async stage =>
    {
        stage.Core.Settings.Server = null;
        stage.Server.Answer = (_, _) => Task.FromResult<HttpResponseMessage?>(FakeServer.Json("<html>"));
        var seen = Seen.In(stage.MakeWindow());

        seen.The<TextBox>().Text = typed;
        seen.Press("Bağlan");

        await ProgramStage.UntilAsync(() => seen.Texts.Contains(reason), "the reason");
        Assert.True(seen.Button("Bağlan").IsEnabled);
        Assert.Equal(typed, seen.The<TextBox>().Text);
        Assert.Null(stage.Core.Settings.Server);
    });

    [Fact]
    public Task Who_goes_back_while_an_address_is_asked_keeps_the_server() => ProgramStage.RunAsync(async stage =>
    {
        var answer = new TaskCompletionSource<HttpResponseMessage?>();
        stage.Server.Answer = (asked, _) => asked.Path == "/api/health" ? answer.Task : throw new HttpRequestException("yok");
        var seen = Seen.In(stage.MakeWindow());
        await ToAddressAsync(seen);

        seen.The<TextBox>().Text = "baska-sunucu.ornek";
        seen.Press("Bağlan");
        seen.Press("Vazgeç");
        Assert.Contains("Giriş", seen.Texts);
        answer.SetResult(FakeServer.Json(new { status = "ok" }));
        await Task.Delay(100);

        Assert.Equal(FakeServer.Address, stage.Core.Settings.Server);
        Assert.Contains("Giriş", seen.Texts);
    });

    [Fact]
    public Task Only_the_workspace_of_the_person_at_work_is_there_for_eyes_keys_and_screen_readers() => ProgramStage.RunAsync(async stage =>
    {
        var window = stage.MakeWindow();
        var seen = Seen.In(window);

        await stage.SignInAsync("ayse");
        Assert.Contains("Test ayse", seen.Texts);
        Assert.DoesNotContain("Giriş", seen.Texts);

        await stage.SignInAsync("mehmet");
        Assert.Contains("Test mehmet", seen.Texts);
        Assert.DoesNotContain("Test ayse", seen.Texts);

        stage.Workspaces.SwitchUser();
        Assert.Contains("Adınızı seçin.", seen.Texts);
        Assert.Empty(seen.All<WorkspaceView>());
        // What is collapsed neither Tab nor UI Automation finds; hidden or only covered would not do.
        Assert.Equal([Visibility.Collapsed, Visibility.Collapsed], Views(window).Select(view => view.Visibility));
    });

    [Fact]
    public Task Who_comes_back_finds_the_same_view() => ProgramStage.RunAsync(async stage =>
    {
        var seen = Seen.In(stage.MakeWindow());
        await stage.SignInAsync("ayse");
        var hers = seen.The<WorkspaceView>();
        await stage.SignInAsync("mehmet");

        await stage.SignInAsync("ayse");

        Assert.Same(hers, seen.The<WorkspaceView>());
    });

    [Fact]
    public Task The_view_of_a_workspace_that_is_closed_goes() => ProgramStage.RunAsync(async stage =>
    {
        var window = stage.MakeWindow();
        var seen = Seen.In(window);
        await stage.SignInAsync("ayse");

        await stage.Workspaces.SignOutAsync();

        Assert.Contains("Giriş", seen.Texts);
        await ProgramStage.UntilAsync(() => !Views(window).Any(), "the end of the view");
    });

    [Fact]
    public Task After_the_end_of_a_session_the_name_is_chosen_and_the_tabs_are_hidden() => ProgramStage.RunAsync(async stage =>
    {
        var seen = Seen.In(stage.MakeWindow());
        var workspace = await stage.SignInAsync("ayse", tabs: 2);

        await stage.EndSessionAsync(workspace);

        Assert.Equal(["Oturumunuz sona erdi", ProgramTexts.SessionEndedText, "ayse", "Şifre", "Geri", "Giriş yap", "Sunucu: sunucu.ornek", "Ayarlar"], seen.Texts);
    });

    [Fact]
    public Task The_sign_in_is_another_one_each_time_so_nothing_typed_is_left() => ProgramStage.RunAsync(async stage =>
    {
        var seen = Seen.In(stage.MakeWindow());
        seen.The<PasswordBox>().Password = ProgramStage.Password;
        seen.The<TextBox>().Text = "ayse";

        await stage.SignInAsync("ayse");
        stage.Workspaces.SwitchUser();
        seen.Press("Başka kullanıcı");

        Assert.Equal(("", ""), (seen.The<TextBox>().Text, seen.The<PasswordBox>().Password));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task A_window_of_ours_goes_with_the_person_it_belongs_to(bool isSwitch) => ProgramStage.RunAsync(async stage =>
    {
        var seen = Seen.In(stage.MakeWindow());
        var workspace = await stage.SignInAsync("ayse");
        var isClosed = false;
        stage.InOver = window =>
        {
            window.Closed += (_, _) => isClosed = true;
            _ = isSwitch ? Switch() : stage.Workspaces.SignOutAsync();
        };

        ChooseSettings(seen);
        await ProgramStage.UntilAsync(() => isClosed, "the end of the settings");

        Assert.Empty(seen.All<WorkspaceView>());

        Task Switch()
        {
            stage.Workspaces.SwitchUser();
            return Task.CompletedTask;
        }
    });

    [Fact]
    public Task Settings_that_come_too_late_for_the_person_who_wanted_them_do_not_open() => ProgramStage.RunAsync(async stage =>
    {
        var seen = Seen.In(stage.MakeWindow());
        await stage.SignInAsync("ayse");
        // The window has heard of her wish by then, and has not come to it yet.
        seen.The<WorkspaceView>().SettingsRequested += stage.Workspaces.SwitchUser;

        ChooseSettings(seen);
        await Task.Delay(50);

        Assert.Null(stage.Workspaces.Front);
        Assert.Empty(stage.Asked);
    });

    [Fact]
    public Task Names_taken_off_in_the_settings_are_gone_from_the_sign_in() => ProgramStage.RunAsync(async stage =>
    {
        stage.Core.Settings.Remember("can");
        stage.Core.Settings.Remember("zeynep");
        var seen = Seen.In(stage.MakeWindow());
        stage.InOver = _ => stage.Core.Settings.Forget("can");

        seen.Press("Ayarlar");

        await ProgramStage.UntilAsync(() => !seen.Texts.Contains("can"), "the shorter list");
        Assert.Contains("zeynep", seen.Texts);
    });

    public static TheoryData<bool, string> KeptCards => new() { { true, "baska-sunucu.ornek" }, { false, "baska-sunucu.ornek" }, { false, "http://localhost:6666" } };

    /// <summary>The cards that try again keep what was typed, and the settings can be opened below them by anybody who comes to the computer.</summary>
    [Theory]
    [MemberData(nameof(KeptCards))]
    public Task A_password_that_was_typed_for_one_server_never_goes_to_another(bool isWaiting, string other) => ProgramStage.RunAsync(async stage =>
    {
        stage.Server.Answer = (asked, _) => asked.Path == "/api/health" ? Task.FromResult<HttpResponseMessage?>(FakeServer.Json(new { status = "ok" }))
            : isWaiting ? SignInViewTests.Device(DeviceStatus.Pending)
            : throw new HttpRequestException("bağlantı yok");
        var window = stage.MakeWindow();
        var seen = Seen.In(window);
        var again = isWaiting ? ProgramTexts.ApprovedTryAgain : ProgramTexts.TryAgain;
        seen.The<TextBox>().Text = "ayse";
        seen.The<PasswordBox>().Password = ProgramStage.Password;
        seen.Press("Giriş yap");
        await ProgramStage.UntilAsync(() => seen.Buttons.Contains(again), "the further try");

        MainWindowLeavingTests.InSettings(stage, other, "Değiştir");
        seen.Press("Ayarlar");
        await ProgramStage.UntilAsync(() => stage.Core.Settings.Server != FakeServer.Address, "the other server");

        Assert.DoesNotContain(again, seen.Buttons);
        Assert.Equal("", seen.The<PasswordBox>().Password);
        Assert.False(Holdings.Of(window).Contains(ProgramStage.Password));
        Assert.Equal(FakeServer.Address.Host, Assert.Single(stage.Server.To(FakeServer.LoginPath)).Host);
    });

    /// <summary>"Ayarlar" was pressed, and Enter before the settings came.</summary>
    [Fact]
    public Task An_answer_of_the_server_before_says_and_keeps_nothing_at_the_new_one() => ProgramStage.RunAsync(async stage =>
    {
        var answer = new TaskCompletionSource<HttpResponseMessage?>();
        stage.Server.Answer = (asked, _) => asked.Path == FakeServer.LoginPath ? answer.Task : Task.FromResult<HttpResponseMessage?>(FakeServer.Json(new { status = "ok" }));
        var window = stage.MakeWindow();
        var seen = Seen.In(window);
        var before = seen.The<SignInView>();
        seen.The<TextBox>().Text = "ayse";
        seen.The<PasswordBox>().Password = ProgramStage.Password;
        MainWindowLeavingTests.InSettings(stage, "baska-sunucu.ornek", "Değiştir");
        seen.Press("Ayarlar");
        seen.Press("Giriş yap");
        await ProgramStage.UntilAsync(() => stage.Core.Settings.Server == OtherServer, "the other server");
        var texts = seen.Texts;

        answer.SetResult(await SignInViewTests.Device(DeviceStatus.Pending));
        await ProgramStage.UntilAsync(() => before.IsEnabled, "the answer");

        Assert.NotSame(before, seen.The<SignInView>());
        Assert.Equal(texts, seen.Texts);
        Assert.Equal(("", ""), (seen.The<TextBox>().Text, seen.The<PasswordBox>().Password));
        Assert.All(new object[] { window, before }, part => Assert.False(Holdings.Of(part).Contains(ProgramStage.Password)));
        Assert.Equal(FakeServer.Address.Host, Assert.Single(stage.Server.To(FakeServer.LoginPath)).Host);
    });

    [Fact]
    public Task A_computer_that_wakes_up_at_the_sign_in_forgets_the_password_it_kept_too_long() => ProgramStage.RunAsync(async stage =>
    {
        stage.Server.Answer = (_, _) => throw new HttpRequestException("bağlantı yok");
        var window = stage.MakeWindow();
        var seen = Seen.In(window);
        seen.The<TextBox>().Text = "ayse";
        seen.The<PasswordBox>().Password = ProgramStage.Password;
        seen.Press("Giriş yap");
        await ProgramStage.UntilAsync(() => seen.Buttons.Contains(ProgramTexts.TryAgain), "the further try");

        stage.Clock.Sleep(TimeSpan.FromHours(1));
        window.BackAgain();

        Assert.Contains(ProgramTexts.PasswordForgotten, seen.Texts);
    });

    /// <summary>Anybody who is alone at the computer can change it, and without a word the next person would give their password to whoever did.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task After_the_server_was_changed_at_the_sign_in_every_step_says_where_the_password_goes(bool isPackaged) => ProgramStage.RunAsync(async stage =>
    {
        Healthy(stage);
        stage.PackagedServer = isPackaged ? FakeServer.Address : null;
        stage.Core.Settings.Remember("ayse");
        var seen = Seen.In(stage.MakeWindow());
        Assert.Contains("Sunucu: sunucu.ornek", seen.Texts);
        Assert.DoesNotContain(seen.Texts, text => text.StartsWith("Bu program ", StringComparison.Ordinal));

        MainWindowLeavingTests.InSettings(stage, "baska-sunucu.ornek", "Değiştir");
        seen.Press("Ayarlar");
        await ProgramStage.UntilAsync(() => stage.Core.Settings.Server == OtherServer, "the other server");

        AssertSaid();
        seen.Press("ayse");
        AssertSaid();

        void AssertSaid()
        {
            Assert.Contains("Sunucu: baska-sunucu.ornek", seen.Texts);
            Assert.Equal(isPackaged, seen.Texts.Contains(
                "Bu program sunucu.ornek için hazırlandı, ama şimdi baska-sunucu.ornek adresine bağlı. Sunucunun değiştiğini size kimse söylemediyse giriş yapmayın, yöneticinize sorun."));
        }
    });

    [Fact]
    public Task That_the_computer_was_not_kept_is_said_in_the_workspace_that_opened() => ProgramStage.RunAsync(async stage =>
    {
        stage.Computer.CannotWrite = true;
        var seen = Seen.In(stage.MakeWindow());
        seen.The<TextBox>().Text = "ayse";
        seen.The<PasswordBox>().Password = ProgramStage.Password;

        seen.Press("Giriş yap");

        await ProgramStage.UntilAsync(() => seen.Texts.Contains(DesktopTexts.ComputerNotKept), "the sentence");
        Assert.Contains("Test ayse", seen.Texts);
    });

    [Fact]
    public Task An_error_nobody_caught_is_said_where_the_person_looks() => ProgramStage.RunAsync(async stage =>
    {
        var window = stage.MakeWindow();
        var seen = Seen.In(window);

        window.SayError();
        Assert.Contains(ProgramTexts.SomethingWentWrong, seen.Texts);

        await stage.SignInAsync("ayse");
        Assert.DoesNotContain(ProgramTexts.SomethingWentWrong, seen.Texts);
        window.SayError();
        Assert.Contains(ProgramTexts.SomethingWentWrong, seen.Texts);
    });

    [Theory]
    [InlineData(TabProblem.RuntimeMissing, ProgramTexts.RuntimeMissing, true)]
    [InlineData(TabProblem.RuntimeTooOld, ProgramTexts.RuntimeTooOld, true)]
    [InlineData(TabProblem.FolderNotWritable, ProgramTexts.DataFolder, false)]
    [InlineData(TabProblem.NotStarted, ProgramTexts.BrowserNotStarted, false)]
    public Task Without_the_browser_it_says_what_is_wrong_and_what_to_do(TabProblem problem, string title, bool isAtMicrosoft) => ProgramStage.RunAsync(stage =>
    {
        stage.Browser = () => Task.FromException(new WebStartException(problem));
        var window = stage.MakeWindow();
        var seen = Seen.In(window);

        window.MakeBrowserReady();

        Assert.Equal(title, seen.Texts[0]);
        Assert.Equal(isAtMicrosoft ? ["Kapat", ProgramTexts.ToMicrosoft, "Yeniden dene"] : ["Kapat", "Yeniden dene"], seen.Buttons);
        if (isAtMicrosoft)
        {
            seen.Press(ProgramTexts.ToMicrosoft);
            Assert.Equal([ProblemCard.RuntimePage], stage.OpenedOutside);
        }

        return Task.CompletedTask;
    });

    [Fact]
    public Task Each_try_of_the_browser_is_seen_and_the_sign_in_comes_when_it_is_there() => ProgramStage.RunAsync(stage =>
    {
        stage.Browser = () => Task.FromException(new InvalidOperationException("bozuk"));
        var window = stage.MakeWindow();
        var seen = Seen.In(window);
        window.MakeBrowserReady();
        Assert.Equal(ProgramTexts.BrowserNotStarted, seen.Texts[0]);

        seen.Press("Yeniden dene");
        Assert.Contains(seen.Texts, text => text.StartsWith("Son deneme: ", StringComparison.Ordinal));

        stage.Browser = () => Task.FromException(new WebStartException(TabProblem.RuntimeMissing));
        seen.Press("Yeniden dene");
        Assert.Equal(ProgramTexts.RuntimeMissing, seen.Texts[0]);

        stage.Browser = () => Task.CompletedTask;
        seen.Press("Yeniden dene");
        Assert.Contains("Giriş", seen.Texts);
        return Task.CompletedTask;
    });

    internal static void Healthy(ProgramStage stage) => stage.Server.Answer = (asked, _) =>
        Task.FromResult(asked.Path == "/api/health" ? FakeServer.Json(new { status = "ok" }) : null);

    /// <summary>"Ayarlar" of the person at work. It stands in a menu, which does not open for it: that would be a window on the screen of whoever works there.</summary>
    internal static void ChooseSettings(Seen seen) => Hand.Choose(seen.The<WorkspaceView>().Person.Menu.Settings);

    /// <summary>From a server that was not reached to its address.</summary>
    internal static async Task ToAddressAsync(Seen seen)
    {
        seen.The<TextBox>().Text = "ayse";
        seen.The<PasswordBox>().Password = ProgramStage.Password;
        seen.Press("Giriş yap");
        await ProgramStage.UntilAsync(() => seen.Buttons.Contains("Sunucu adresi"), "the way to the address");
        seen.Press("Sunucu adresi");
    }

    private static IEnumerable<WorkspaceView> Views(MainWindow window) => ((Grid)window.FindName("Views")).Children.Cast<WorkspaceView>();
}
