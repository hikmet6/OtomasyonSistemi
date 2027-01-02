using System.Collections.Specialized;
using System.Net;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.SignIn;
using Otomasyon.Desktop.Tests.Core;
using Otomasyon.Desktop.Tests.Shell;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Auth;

namespace Otomasyon.Desktop.Tests.SignIn;

/// <summary>The way into a workspace: who, the password, and what is said of each answer.</summary>
public sealed class SignInViewTests
{
    [Fact]
    public Task Where_nobody_is_known_it_asks_for_a_name_and_a_password() => ProgramStage.RunAsync(stage =>
    {
        var seen = Open(stage);

        Assert.Equal(["Giriş", "Kullanıcı adı", "Şifre", "Giriş yap", "Sunucu: sunucu.ornek", "Ayarlar"], seen.Texts);
        Assert.Equal(["Giriş yap", "Ayarlar"], seen.Buttons);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Who_has_something_open_stands_first_with_the_number_of_tabs_and_then_the_names_it_knows() => ProgramStage.RunAsync(async stage =>
    {
        stage.Core.Settings.Remember("zeynep");
        stage.Core.Settings.Remember("can");
        await stage.SignInAsync("ayse", tabs: 3);
        await stage.SignInAsync("mehmet");
        stage.Workspaces.SwitchUser();

        var (view, seen) = OpenView(stage);

        Assert.Equal(["Giriş", "Adınızı seçin.", "3 sekmesi açık", "ayse", "Çalışma alanı açık", "mehmet", "can", "zeynep", "Başka kullanıcı", "Sunucu: sunucu.ornek", "Ayarlar"], seen.Texts);
        Assert.Equal(
            [
                "ayse: 3 sekmesi açık", "ayse: Çalışma alanını kapat",
                "mehmet: Çalışma alanı açık", "mehmet: Çalışma alanını kapat",
                "can", "can: Listeden kaldır",
                "zeynep", "zeynep: Listeden kaldır",
                "Başka kullanıcı", "Ayarlar",
            ],
            seen.Buttons);
        // With Tab too one comes from a name to its own cross: on that of the next one an Enter would take away somebody else.
        Assert.Equal(seen.Buttons, TabOrder.In(view).Cast<FrameworkElement>().Select(Seen.Name));
    });

    [Fact]
    public Task Who_is_chosen_gives_only_the_password_and_Enter_signs_in() => ProgramStage.RunAsync(async stage =>
    {
        stage.Core.Settings.Remember("ayse");
        var seen = Open(stage);

        seen.Press("ayse");
        Assert.Equal(["Giriş", "ayse", "Şifre", "Geri", "Giriş yap", "Sunucu: sunucu.ornek", "Ayarlar"], seen.Texts);
        seen.The<PasswordBox>().Password = ProgramStage.Password;
        seen.Enter();

        await ProgramStage.UntilAsync(() => stage.Workspaces.Front is not null, "the workspace");
        Assert.Equal(("ayse", ProgramStage.Password), Attempts(stage).Single());
    });

    [Fact]
    public Task Somebody_else_gives_a_name_too() => ProgramStage.RunAsync(async stage =>
    {
        stage.Core.Settings.Remember("ayse");
        var seen = Open(stage);

        seen.Press("Başka kullanıcı");
        Type(seen, "mehmet");
        seen.Press("Giriş yap");

        await ProgramStage.UntilAsync(() => stage.Workspaces.Front is not null, "the workspace");
        Assert.Equal("mehmet", stage.Workspaces.Front!.User.UserName);
    });

    [Fact]
    public Task Back_and_Escape_lead_to_the_list_again() => ProgramStage.RunAsync(stage =>
    {
        stage.Core.Settings.Remember("ayse");
        var seen = Open(stage);

        seen.Press("ayse");
        seen.Press("Geri");
        Assert.Contains("Adınızı seçin.", seen.Texts);
        seen.Press("Başka kullanıcı");
        seen.Escape();
        Assert.Contains("Adınızı seçin.", seen.Texts);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("", "", "Kullanıcı adı gerekli.")]
    [InlineData("  ", "GIZLI", "Kullanıcı adı gerekli.")]
    [InlineData("ayse", "", "Şifre gerekli.")]
    public Task What_is_missing_is_said_without_asking_the_server(string name, string password, string said) => ProgramStage.RunAsync(stage =>
    {
        var seen = Open(stage);

        Type(seen, name, password);
        seen.Press("Giriş yap");

        Assert.Contains(said, seen.Texts);
        Assert.Empty(stage.Server.Requests);
        return Task.CompletedTask;
    });

    [Fact]
    public Task While_the_server_is_asked_it_says_so_and_nothing_can_be_pressed() => ProgramStage.RunAsync(async stage =>
    {
        var answer = new TaskCompletionSource<HttpResponseMessage?>();
        stage.Server.Answer = (_, _) => answer.Task;
        var seen = Open(stage);

        Type(seen, "ayse");
        seen.Enter();
        seen.Enter();

        Assert.Contains("Sunucuya soruluyor…", seen.Texts);
        Assert.Equal("", seen.The<PasswordBox>().Password);
        Control[] parts = [.. seen.All<Button>(), seen.The<PasswordBox>(), seen.The<TextBox>()];
        Assert.All(parts, part => Assert.False(part.IsEnabled));

        answer.SetResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        await ProgramStage.UntilAsync(() => seen.Button("Giriş yap").IsEnabled, "the answer");
        Assert.DoesNotContain("Sunucuya soruluyor…", seen.Texts);
        Assert.Single(stage.Server.To(FakeServer.LoginPath));
    });

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, LoginOutcome.InvalidCredentials)]
    [InlineData(HttpStatusCode.Locked, LoginOutcome.LockedOut)]
    [InlineData(HttpStatusCode.TooManyRequests, LoginOutcome.TooManyAttempts)]
    [InlineData(HttpStatusCode.Forbidden, LoginOutcome.NotAllowedOnDevice)]
    [InlineData(HttpStatusCode.InternalServerError, LoginOutcome.Failed)]
    public Task A_refusal_is_said_in_the_words_of_the_web_and_the_name_stays(HttpStatusCode status, LoginOutcome refusal) => ProgramStage.RunAsync(async stage =>
    {
        stage.Server.Answer = (_, _) => FakeServer.Status(status);
        var seen = Open(stage);

        Type(seen, "ayse");
        seen.Press("Giriş yap");

        await ProgramStage.UntilAsync(() => seen.Texts.Contains(LoginTexts.ForOutcome(refusal)), "the refusal");
        Assert.Equal(("ayse", ""), (seen.The<TextBox>().Text, seen.The<PasswordBox>().Password));
        Assert.Null(stage.Workspaces.Front);
    });

    [Fact]
    public Task A_revoked_computer_is_told_so() => ProgramStage.RunAsync(async stage =>
    {
        stage.Server.Answer = (_, _) => Device(DeviceStatus.Revoked);
        var seen = Open(stage);

        Type(seen, "ayse");
        seen.Press("Giriş yap");

        await ProgramStage.UntilAsync(() => seen.Texts.Contains(LoginTexts.ForOutcome(LoginOutcome.DeviceRevoked)), "the refusal");
    });

    [Fact]
    public Task A_computer_that_waits_says_its_name_and_where_it_is_approved_and_tries_again_without_a_password() => ProgramStage.RunAsync(async stage =>
    {
        stage.Server.Answer = (_, _) => Device(DeviceStatus.Pending);
        var seen = Open(stage);
        Type(seen, "ayse");
        seen.Press("Giriş yap");
        await ProgramStage.UntilAsync(() => seen.Texts.Contains("Cihaz onay bekliyor"), "the waiting computer");

        Assert.Equal(
            [
                LoginTexts.WaitingTitle,
                "Bu bilgisayar ilk kez kullanılıyor ve yönetici onayı bekliyor. Yöneticiniz onayladıktan sonra aşağıdaki düğmeye basın; 5 dakika içinde şifreniz yeniden sorulmaz.",
                "Yöneticinizin göreceği ad", "Masaüstü uygulaması · MAGAZA-PC",
                "Onaylanacağı yer", "Web uygulaması, Cihazlar ekranı, “Onay bekleyenler”",
                "Başka kullanıcıyla giriş", "Onaylandı, yeniden dene", "Sunucu: sunucu.ornek", "Ayarlar",
            ],
            seen.Texts);

        seen.Press("Onaylandı, yeniden dene");
        await ProgramStage.UntilAsync(() => seen.Texts.Contains("Cihaz henüz onaylanmadı."), "the second answer");

        stage.Server.Answer = null;
        seen.Enter();
        await ProgramStage.UntilAsync(() => stage.Workspaces.Front is not null, "the workspace");
        Assert.Equal([("ayse", ProgramStage.Password), ("ayse", ProgramStage.Password), ("ayse", ProgramStage.Password)], Attempts(stage));
    });

    [Fact]
    public Task The_computer_that_waits_lets_somebody_else_sign_in() => ProgramStage.RunAsync(async stage =>
    {
        stage.Core.Settings.Remember("mehmet");
        stage.Server.Answer = (_, _) => Device(DeviceStatus.Pending);
        var seen = Open(stage);
        seen.Press("mehmet");
        seen.The<PasswordBox>().Password = ProgramStage.Password;
        seen.Enter();
        await ProgramStage.UntilAsync(() => seen.Texts.Contains("Cihaz onay bekliyor"), "the waiting computer");

        seen.Press("Başka kullanıcıyla giriş");

        Assert.Contains("Adınızı seçin.", seen.Texts);
    });

    public static TheoryData<bool, string> Unreached => new() { { true, DesktopTexts.ServerNotReached }, { false, DesktopTexts.NoAnswer } };

    [Theory]
    [MemberData(nameof(Unreached))]
    public Task A_server_that_is_not_reached_is_tried_again_without_a_password_or_looked_for_elsewhere(bool isGone, string said) => ProgramStage.RunAsync(async stage =>
    {
        stage.Server.Answer = async (_, late) =>
        {
            if (isGone)
            {
                throw new HttpRequestException("bağlantı yok");
            }

            await Task.Delay(Timeout.Infinite, late);
            return null;
        };
        var (view, seen) = OpenView(stage);
        var addresses = 0;
        view.AddressWanted += () => addresses++;
        Type(seen, "ayse");
        seen.Press("Giriş yap");
        await LateAsync(stage, 1);
        await ProgramStage.UntilAsync(() => seen.Texts.Contains(said), "the word about the server");
        Assert.Equal("Giriş yapılamadı", seen.Texts[0]);
        Assert.Equal(["Geri", "Sunucu adresi", "Yeniden dene", "Ayarlar"], seen.Buttons);

        seen.Press("Sunucu adresi");
        Assert.Equal(1, addresses);

        seen.Press("Yeniden dene");
        await LateAsync(stage, 2);
        await ProgramStage.UntilAsync(() => seen.Button("Yeniden dene").IsEnabled, "the second answer");
        Assert.Contains(said, seen.Texts);

        stage.Server.Answer = null;
        seen.Enter();
        await ProgramStage.UntilAsync(() => stage.Workspaces.Front is not null, "the workspace");
        Assert.All(Attempts(stage), attempt => Assert.Equal(("ayse", ProgramStage.Password), attempt));
    });

    [Fact]
    public Task A_refusal_after_a_further_try_asks_for_the_password_again() => ProgramStage.RunAsync(async stage =>
    {
        stage.Server.Answer = (_, _) => Device(DeviceStatus.Pending);
        var seen = Open(stage);
        Type(seen, "ayse");
        seen.Press("Giriş yap");
        await ProgramStage.UntilAsync(() => seen.Texts.Contains("Cihaz onay bekliyor"), "the waiting computer");

        stage.Server.Answer = (_, _) => FakeServer.Status(HttpStatusCode.Unauthorized);
        seen.Press("Onaylandı, yeniden dene");

        await ProgramStage.UntilAsync(() => seen.Texts.Contains(LoginTexts.ForOutcome(LoginOutcome.InvalidCredentials)), "the refusal");
        Assert.Contains("ayse", seen.Texts);
        Assert.Equal("", seen.The<PasswordBox>().Password);
    });

    [Fact]
    public Task A_computer_whose_record_was_not_kept_is_told_beside_every_answer() => ProgramStage.RunAsync(async stage =>
    {
        stage.Computer.CannotWrite = true;
        stage.Server.Answer = (_, _) => Device(DeviceStatus.Pending);
        var (view, seen) = OpenView(stage);
        List<string> afterwards = [];
        view.SaidAfterwards += afterwards.Add;

        Type(seen, "ayse");
        seen.Press("Giriş yap");
        await ProgramStage.UntilAsync(() => seen.Texts.Contains("Cihaz onay bekliyor"), "the waiting computer");
        Assert.Contains(DesktopTexts.ComputerNotKept, seen.Texts);

        stage.Server.Answer = (_, _) => Device(DeviceStatus.Revoked);
        seen.Press("Onaylandı, yeniden dene");
        await ProgramStage.UntilAsync(() => seen.Texts.Any(text => text.Contains(LoginTexts.ForOutcome(LoginOutcome.DeviceRevoked)!)), "the refusal");
        Assert.Contains(seen.Texts, text => text.EndsWith(DesktopTexts.ComputerNotKept));
        Assert.Empty(afterwards);

        stage.Server.Answer = null;
        seen.The<PasswordBox>().Password = ProgramStage.Password;
        seen.Enter();
        await ProgramStage.UntilAsync(() => afterwards.Count > 0, "the word in the workspace");
        Assert.Equal([DesktopTexts.ComputerNotKept], afterwards);
        Assert.NotNull(stage.Workspaces.Front);
    });

    /// <summary>Another program holds its file for a moment. Sent without it, the computer would be a new one that waits for its approval.</summary>
    [Fact]
    public Task A_computer_whose_record_cannot_be_read_now_is_told_and_the_server_is_not_asked() => ProgramStage.RunAsync(async stage =>
    {
        stage.Computer.CannotRead = true;
        var seen = Open(stage);
        Type(seen, "ayse");
        seen.Press("Giriş yap");

        await ProgramStage.UntilAsync(() => seen.Texts.Contains(DesktopTexts.ComputerNotRead), "the word about the computer");
        Assert.Empty(stage.Server.Requests);
        Assert.Equal("ayse", seen.The<TextBox>().Text);

        stage.Computer.CannotRead = false;
        seen.The<PasswordBox>().Password = ProgramStage.Password;
        seen.Enter();
        await ProgramStage.UntilAsync(() => stage.Workspaces.Front is not null, "the workspace");
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task When_it_cannot_be_read_at_a_further_try_the_next_one_needs_no_password_either(bool isWaiting) => ProgramStage.RunAsync(async stage =>
    {
        stage.Server.Answer = (_, _) => isWaiting ? Device(DeviceStatus.Pending) : throw new HttpRequestException("bağlantı yok");
        var again = isWaiting ? "Onaylandı, yeniden dene" : "Yeniden dene";
        var seen = Open(stage);
        Type(seen, "ayse");
        seen.Press("Giriş yap");
        await ProgramStage.UntilAsync(() => seen.Buttons.Contains(again), "the further try");

        stage.Computer.CannotRead = true;
        seen.Press(again);
        await ProgramStage.UntilAsync(() => seen.Texts.Contains(DesktopTexts.ComputerNotRead), "the word about the computer");

        stage.Computer.CannotRead = false;
        stage.Server.Answer = null;
        seen.Press(again);
        await ProgramStage.UntilAsync(() => stage.Workspaces.Front is not null, "the workspace");
    });

    [Fact]
    public Task For_a_fourth_person_it_says_why_there_is_no_room_where_one_can_be_closed() => ProgramStage.RunAsync(async stage =>
    {
        foreach (var name in new[] { "ayse", "mehmet", "can" })
        {
            await stage.SignInAsync(name);
        }

        stage.Workspaces.SwitchUser();
        var seen = Open(stage);

        seen.Press("Başka kullanıcı");
        Type(seen, "zeynep");
        seen.Press("Giriş yap");

        await ProgramStage.UntilAsync(() => seen.Texts.Contains(DesktopTexts.NoRoom), "the word about the room");
        Assert.Contains("ayse: Çalışma alanını kapat", seen.Buttons);
    });

    [Fact]
    public Task A_session_that_ended_is_said_and_its_person_is_chosen() => ProgramStage.RunAsync(async stage =>
    {
        var workspace = await stage.SignInAsync("ayse", tabs: 2);
        await stage.EndSessionAsync(workspace);

        var seen = Open(stage);
        Assert.Equal(["Oturumunuz sona erdi", "Şifrenizi girin; sekmeleriniz bıraktığınız gibi duruyor.", "ayse", "Şifre", "Geri", "Giriş yap", "Sunucu: sunucu.ornek", "Ayarlar"], seen.Texts);

        seen.The<PasswordBox>().Password = ProgramStage.Password;
        seen.Enter();
        await ProgramStage.UntilAsync(() => workspace.Locked is null, "the same workspace");
        Assert.Equal(2, workspace.Tabs.All.Count);
    });

    [Fact]
    public Task A_name_is_taken_off_the_list_at_once() => ProgramStage.RunAsync(stage =>
    {
        stage.Core.Settings.Remember("ayse");
        stage.Core.Settings.Remember("mehmet");
        var seen = Open(stage);

        seen.Press("ayse: Listeden kaldır");
        Assert.Equal(["mehmet"], stage.Core.Settings.Names);
        Assert.DoesNotContain("ayse", seen.Texts);
        seen.Press("mehmet: Listeden kaldır");

        Assert.Contains("Kullanıcı adı", seen.Texts);
        Assert.Empty(stage.Asked);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_workspace_with_tabs_is_closed_only_after_a_warning() => ProgramStage.RunAsync(async stage =>
    {
        await stage.SignInAsync("ayse", tabs: 3);
        stage.Workspaces.SwitchUser();
        var seen = Open(stage);

        stage.Reply = "Vazgeç";
        seen.Press("ayse: Çalışma alanını kapat");
        await ProgramStage.UntilAsync(() => seen.Button("Ayarlar").IsEnabled, "the end of the question");
        Assert.Equal(
            ["Çalışma alanı kapatılsın mı?", "Açık sekmeleri kapanır, kaydedilmemiş bilgiler kaybolur.", "ayse: 3 sekmesi açık", "Vazgeç", "Kapat"],
            Assert.Single(stage.Asked));
        Assert.Single(stage.Workspaces.All);

        stage.Reply = "Kapat";
        seen.Press("ayse: Çalışma alanını kapat");
        await ProgramStage.UntilAsync(() => stage.Workspaces.All.Count == 0, "the closed workspace");

        // The name stays known.
        Assert.Contains("ayse", seen.Buttons);
        await ProgramStage.UntilAsync(() => stage.Server.Sessions.Count == 0, "the sign-out");
    });

    [Fact]
    public Task Where_nothing_can_be_lost_nobody_is_asked() => ProgramStage.RunAsync(async stage =>
    {
        await stage.SignInAsync("ayse");
        stage.Workspaces.SwitchUser();
        var seen = Open(stage);

        seen.Press("ayse: Çalışma alanını kapat");

        await ProgramStage.UntilAsync(() => stage.Workspaces.All.Count == 0, "the closed workspace");
        Assert.Empty(stage.Asked);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Caps_lock_is_said_where_the_password_is_typed(bool isOn) => ProgramStage.RunAsync(stage =>
    {
        var seen = new Seen(new SignInView(stage.Core, stage.Questions, stage.Clock, stage.PackagedServer, () => isOn));

        Assert.Equal(isOn, seen.Texts.Contains("Caps Lock açık."));
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_keyboard_is_where_the_person_goes_on() => ProgramStage.RunAsync(async stage =>
    {
        stage.Core.Settings.Remember("ayse");
        var (view, seen) = OpenView(stage);
        seen.StandInActiveWindow();
        // The window gives it to the first step.
        view.TakeFocus();
        Assert.Equal("ayse", Keyboard());

        Assert.Equal("Kullanıcı adı", After("Başka kullanıcı"));
        Assert.Equal("ayse", After("Geri"));
        Assert.Equal("Şifre", After("ayse"));

        stage.Server.Answer = (_, _) => FakeServer.Status(HttpStatusCode.Unauthorized);
        seen.The<PasswordBox>().Password = ProgramStage.Password;
        Assert.Equal("Şifre", await AnsweredAsync("Giriş yap"));
        stage.Server.Answer = (_, _) => throw new HttpRequestException("bağlantı yok");
        seen.The<PasswordBox>().Password = ProgramStage.Password;
        Assert.Equal("Yeniden dene", await AnsweredAsync("Giriş yap"));
        stage.Server.Answer = (_, _) => Device(DeviceStatus.Pending);
        Assert.Equal("Onaylandı, yeniden dene", await AnsweredAsync("Yeniden dene"));
        Assert.Equal("ayse", After("Başka kullanıcıyla giriş"));

        string? Keyboard() => seen.Asked() is Control part ? Seen.Name(part) : null;

        string? After(string pressed)
        {
            seen.Press(pressed);
            return Keyboard();
        }

        async Task<string?> AnsweredAsync(string pressed)
        {
            seen.Press(pressed);
            await ProgramStage.UntilAsync(() => view.IsEnabled, "the answer");
            return Keyboard();
        }
    });

    /// <summary>In what belongs to the view: a closed card or an answer that was waited for could hold on to it unseen.</summary>
    [Fact]
    public Task The_password_is_kept_only_while_a_further_try_needs_it() => ProgramStage.RunAsync(async stage =>
    {
        stage.Core.Settings.Remember("ayse");
        stage.Server.Answer = (_, _) => Device(DeviceStatus.Pending);
        var (view, seen) = OpenView(stage);
        seen.Press("ayse");
        seen.The<PasswordBox>().Password = ProgramStage.Password;
        seen.Enter();
        await ProgramStage.UntilAsync(() => seen.Texts.Contains("Cihaz onay bekliyor"), "the waiting computer");
        Assert.True(Holdings.Of(view).Contains(ProgramStage.Password));

        seen.Press("Başka kullanıcıyla giriş");
        Assert.False(Holdings.Of(view).Contains(ProgramStage.Password));

        seen.Press("ayse");
        stage.Server.Answer = (_, _) => FakeServer.Status(HttpStatusCode.Unauthorized);
        seen.The<PasswordBox>().Password = ProgramStage.Password;
        seen.Enter();
        await ProgramStage.UntilAsync(() => seen.Texts.Contains(LoginTexts.ForOutcome(LoginOutcome.InvalidCredentials)), "the refusal");
        Assert.False(Holdings.Of(view).Contains(ProgramStage.Password));
        Assert.DoesNotContain(stage.Logs.Lines, line => line.Contains(ProgramStage.Password));
    });

    /// <summary>Whoever typed it may have gone home, and the button would let anybody work as them.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task A_password_is_kept_for_five_minutes_and_a_further_try_does_not_prolong_that(bool isWaiting) => ProgramStage.RunAsync(async stage =>
    {
        var (view, seen, again) = await KeptAsync(stage, isWaiting);
        stage.Clock.Advance(TimeSpan.FromMinutes(4));
        seen.Press(again);
        await ProgramStage.UntilAsync(() => view.IsEnabled, "the second answer");
        Assert.Contains(again, seen.Buttons);

        stage.Clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Contains("Girdiğiniz şifre, güvenliğiniz için 5 dakika sonra unutuldu. Yeniden girin.", seen.Texts);
        Assert.Contains("ayse", seen.Texts);
        Assert.Equal("", seen.The<PasswordBox>().Password);
        Assert.False(Holdings.Of(view).Contains(ProgramStage.Password));
        Assert.Equal(2, stage.Server.To(FakeServer.LoginPath).Count);
    });

    [Fact]
    public Task An_answer_that_comes_after_the_five_minutes_finds_no_card_that_keeps_it() => ProgramStage.RunAsync(async stage =>
    {
        var (view, seen, again) = await KeptAsync(stage, isWaiting: true);
        var answer = new TaskCompletionSource<HttpResponseMessage?>();
        stage.Server.Answer = (_, _) => answer.Task;
        stage.Clock.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));
        seen.Press(again);
        await ProgramStage.UntilAsync(() => stage.Server.To(FakeServer.LoginPath).Count == 2, "the question to the server");

        stage.Clock.Advance(TimeSpan.FromSeconds(2));
        answer.SetResult(await Device(DeviceStatus.Pending));
        await ProgramStage.UntilAsync(() => view.IsEnabled, "the answer");

        Assert.Contains(ProgramTexts.PasswordForgotten, seen.Texts);
        Assert.False(Holdings.Of(view).Contains(ProgramStage.Password));
    });

    [Fact]
    public Task A_sign_in_that_is_left_holds_no_password_either() => ProgramStage.RunAsync(async stage =>
    {
        var (view, _, _) = await KeptAsync(stage, isWaiting: false);

        view.Leave();
        stage.Clock.Advance(TimeSpan.FromMinutes(5));

        // Nothing came of the time any more.
        Assert.IsType<NotReachedCard>(view.Place.Child);
    });

    /// <summary>A fault of ours in the middle of a further try. The card stays, and with it what it keeps, but not for longer than before.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task A_further_try_that_breaks_off_leaves_the_password_only_the_time_it_had(bool isWaiting) => ProgramStage.RunAsync(async stage =>
    {
        var (view, seen, again) = await KeptAsync(stage, isWaiting);
        stage.Clock.Advance(TimeSpan.FromMinutes(4));
        // Nobody can show the workspace that opens; the window says in general words that something went wrong.
        ((INotifyCollectionChanged)stage.Workspaces.All).CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Add)
            {
                throw new InvalidOperationException("deneme");
            }
        };
        stage.Server.Answer = null;
        var fault = await FaultOfAsync(() => seen.Press(again));
        Assert.Equal("deneme", fault.Message);
        Assert.Contains(again, seen.Buttons);

        stage.Clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Contains(again, seen.Buttons);
        stage.Clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Contains(ProgramTexts.PasswordForgotten, seen.Texts);
        Assert.False(Holdings.Of(view).Contains(ProgramStage.Password));
    });

    [Theory]
    [InlineData(DeviceStatus.Pending)]
    [InlineData(null)]
    public Task An_answer_for_a_sign_in_that_is_left_makes_no_card_that_keeps_it_again(DeviceStatus? status) => ProgramStage.RunAsync(async stage =>
    {
        var answer = new TaskCompletionSource<HttpResponseMessage?>();
        stage.Server.Answer = (_, _) => answer.Task;
        var (view, seen) = OpenView(stage);
        Type(seen, "ayse");
        seen.Press("Giriş yap");
        await ProgramStage.UntilAsync(() => stage.Server.To(FakeServer.LoginPath).Count == 1, "the question to the server");

        view.Leave();
        if (status is { } known)
        {
            answer.SetResult(await Device(known));
        }
        else
        {
            answer.SetException(new HttpRequestException("bağlantı yok"));
        }

        await ProgramStage.UntilAsync(() => view.IsEnabled, "the answer");
        Assert.IsType<PasswordCard>(view.Place.Child);
        Assert.False(Holdings.Of(view).Contains(ProgramStage.Password));
    });

    /// <summary>The timers stand still while the computer sleeps, and whoever opens the lid may be somebody else.</summary>
    [Fact]
    public Task A_computer_that_wakes_up_forgets_what_it_kept_too_long_and_keeps_the_rest_no_longer() => ProgramStage.RunAsync(async stage =>
    {
        var (view, seen, again) = await KeptAsync(stage, isWaiting: true);

        stage.Clock.Sleep(TimeSpan.FromMinutes(3));
        view.BackAgain();
        Assert.Contains(again, seen.Buttons);
        stage.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Contains(ProgramTexts.PasswordForgotten, seen.Texts);

        seen.The<PasswordBox>().Password = ProgramStage.Password;
        seen.Press("Giriş yap");
        await ProgramStage.UntilAsync(() => seen.Buttons.Contains(again), "the card that tries again");
        stage.Clock.Sleep(TimeSpan.FromMinutes(5));
        Assert.Contains(again, seen.Buttons);
        view.BackAgain();

        Assert.Contains(ProgramTexts.PasswordForgotten, seen.Texts);
        Assert.False(Holdings.Of(view).Contains(ProgramStage.Password));
        view.BackAgain();
        Assert.Contains(ProgramTexts.PasswordForgotten, seen.Texts);
    });

    /// <summary>The window makes the sign-in anew then. This holds also where that is forgotten one day.</summary>
    [Fact]
    public Task What_was_typed_for_another_server_is_asked_for_again() => ProgramStage.RunAsync(async stage =>
    {
        stage.Server.Answer = (_, _) => Device(DeviceStatus.Pending);
        var seen = Open(stage);
        Type(seen, "ayse");
        seen.Press("Giriş yap");
        await ProgramStage.UntilAsync(() => seen.Texts.Contains("Cihaz onay bekliyor"), "the waiting computer");

        await stage.Core.UseServerAsync(new Uri("https://baska-sunucu.ornek/"));
        seen.Press("Onaylandı, yeniden dene");

        Assert.Contains("Sunucu değişti. Şifrenizi yeniden girin.", seen.Texts);
        Assert.Contains("ayse", seen.Texts);
        Assert.Equal("", seen.The<PasswordBox>().Password);
        Assert.Single(stage.Server.Requests);
    });

    private static Seen Open(ProgramStage stage) => OpenView(stage).Seen;

    private static (SignInView View, Seen Seen) OpenView(ProgramStage stage)
    {
        var view = new SignInView(stage.Core, stage.Questions, stage.Clock, stage.PackagedServer, () => false);
        return (view, new Seen(view));
    }

    /// <summary>Somebody signed in, and the card that came of it keeps the password.</summary>
    private static async Task<(SignInView View, Seen Seen, string Again)> KeptAsync(ProgramStage stage, bool isWaiting)
    {
        stage.Server.Answer = (_, _) => isWaiting ? Device(DeviceStatus.Pending) : throw new HttpRequestException("bağlantı yok");
        var again = isWaiting ? "Onaylandı, yeniden dene" : "Yeniden dene";
        var (view, seen) = OpenView(stage);
        Type(seen, "ayse");
        seen.Press("Giriş yap");
        await ProgramStage.UntilAsync(() => seen.Buttons.Contains(again), "the card that tries again");
        return (view, seen, again);
    }

    /// <summary>What nobody caught in the work that begins with this, as the program hears of it.</summary>
    private static async Task<Exception> FaultOfAsync(Action act)
    {
        var fault = new TaskCompletionSource<Exception>();
        Dispatcher.CurrentDispatcher.UnhandledException += Hear;
        try
        {
            act();
            return await fault.Task.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        }
        finally
        {
            Dispatcher.CurrentDispatcher.UnhandledException -= Hear;
        }

        void Hear(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            e.Handled = true;
            fault.TrySetResult(e.Exception);
        }
    }

    private static void Type(Seen seen, string name, string password = ProgramStage.Password)
    {
        seen.The<TextBox>().Text = name;
        seen.The<PasswordBox>().Password = password;
    }

    private static List<(string Name, string Password)> Attempts(ProgramStage stage) =>
    [
        .. stage.Server.To(FakeServer.LoginPath).Select(asked => JsonSerializer.Deserialize<DesktopLoginRequest>(asked.Body, JsonSerializerOptions.Web)!)
            .Select(login => (login.UserName, login.Password)),
    ];

    internal static Task<HttpResponseMessage?> Device(DeviceStatus status) => Task.FromResult<HttpResponseMessage?>(
        FakeServer.Json(new Dictionary<string, string> { [LoginProblem.DeviceStatus] = status.ToString(), [LoginProblem.DeviceToken] = "GIZLI-BEKLEYEN" }, HttpStatusCode.Forbidden));

    /// <summary>The time a server is waited for passes, once it has been asked so often.</summary>
    private static async Task LateAsync(ProgramStage stage, int asked)
    {
        await ProgramStage.UntilAsync(() => stage.Server.To(FakeServer.LoginPath).Count == asked, "the question to the server");
        stage.Clock.Advance(TimeSpan.FromSeconds(20));
    }
}
