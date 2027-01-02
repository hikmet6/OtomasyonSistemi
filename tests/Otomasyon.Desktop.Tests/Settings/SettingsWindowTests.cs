using System.Windows;
using System.Windows.Controls;
using Otomasyon.Desktop.Look;
using Otomasyon.Desktop.Settings;
using Otomasyon.Desktop.Tests.Look;
using Otomasyon.Desktop.Tests.Update;
using Otomasyon.Desktop.Update;

namespace Otomasyon.Desktop.Tests.Settings;

/// <summary>The sections of the settings and what is done in each.</summary>
public sealed class SettingsWindowTests
{
    [Fact]
    public Task Each_section_is_chosen_from_the_list() => ProgramStage.RunAsync(stage =>
    {
        var seen = Open(stage);

        Assert.Equal(["Sunucu", "Kişiler", "Bu bilgisayar", "Program"], seen.The<ListBox>().Items.Cast<object>().Select(section => section.ToString()));
        // The server is the first, with the address that is worked with.
        Assert.Equal("https://sunucu.ornek", seen.The<TextBox>().Text);
        Assert.Equal(["Bağlan", "Kapat"], seen.Buttons);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_person_is_taken_off_and_one_with_an_open_workspace_stays() => ProgramStage.RunAsync(async stage =>
    {
        stage.Core.Settings.Remember("can");
        await stage.SignInAsync("ayse");
        var seen = Open(stage, "Kişiler");
        Assert.Equal(["can: Listeden kaldır", "Kapat"], seen.Buttons);

        seen.Press("can: Listeden kaldır");

        Assert.Equal(["ayse"], stage.Core.Settings.Names);
        Assert.DoesNotContain("can", seen.Texts);
        Assert.Contains("ayse", seen.Texts);
        Assert.Contains(ProgramTexts.WorkspaceOpen, seen.Texts);
    });

    [Fact]
    public Task The_keyboard_goes_on_to_the_next_name_and_from_the_last_one_to_the_sections() => ProgramStage.RunAsync(async stage =>
    {
        foreach (var name in new[] { "can", "zeynep", "mehmet" })
        {
            stage.Core.Settings.Remember(name);
        }

        await stage.SignInAsync("ayse");
        var seen = Inside(stage, "Kişiler");
        Assert.Equal(["mehmet: Listeden kaldır", "zeynep: Listeden kaldır", "can: Listeden kaldır"], seen.Buttons.Take(3));

        Assert.Equal("can: Listeden kaldır", After("zeynep: Listeden kaldır"));
        // Below it there is none any more.
        Assert.Equal("mehmet: Listeden kaldır", After("can: Listeden kaldır"));
        seen.Press("mehmet: Listeden kaldır");
        Assert.Same(seen.The<ListBox>(), seen.Asked());

        string After(string pressed)
        {
            seen.Press(pressed);
            return Seen.Name(Assert.IsType<Button>(seen.Asked()));
        }
    });

    [Fact]
    public Task Where_nobody_is_remembered_it_says_so() => ProgramStage.RunAsync(stage =>
    {
        Assert.Contains(ProgramTexts.NobodyKnown, Open(stage, "Kişiler").Texts);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("Unut", false, ProgramTexts.ComputerForgotten, null)]
    [InlineData("Unut", true, ProgramTexts.ComputerNotForgotten, "kayıt")]
    [InlineData("Vazgeç", false, null, "kayıt")]
    public Task The_computer_is_forgotten_after_a_question_that_says_what_comes(string reply, bool isDiskBroken, string? said, string? left) => ProgramStage.RunAsync(async stage =>
    {
        stage.Computer.Token = "kayıt";
        stage.Computer.CannotWrite = isDiskBroken;
        stage.Reply = reply;
        var seen = Open(stage, "Bu bilgisayar");
        Assert.Contains(stage.Core.SignIn.ComputerName, seen.Texts);
        Assert.Contains(ProgramTexts.WhyForget, seen.Texts);

        seen.Press(ProgramTexts.ForgetComputer);
        await ProgramStage.UntilAsync(() => seen.Button(ProgramTexts.ForgetComputer).IsEnabled, "the answer");

        Assert.Equal([[ProgramTexts.ForgetQuestion, ProgramTexts.ForgetText, "Vazgeç", "Unut"]], stage.Asked);
        Assert.Equal(left, stage.Computer.Token);
        string[] outcomes = [ProgramTexts.ComputerForgotten, ProgramTexts.ComputerNotForgotten];
        Assert.Equal(said is null ? [] : [said], seen.Texts.Intersect(outcomes));
    });

    /// <summary>The button is switched off while it is asked, and a button that is switched off loses the keyboard.</summary>
    [Fact]
    public Task After_the_question_the_keyboard_is_on_its_button_again() => ProgramStage.RunAsync(async stage =>
    {
        stage.Reply = "Vazgeç";
        var seen = Inside(stage, "Bu bilgisayar");
        var button = seen.Button(ProgramTexts.ForgetComputer);

        seen.Press(ProgramTexts.ForgetComputer);
        await ProgramStage.UntilAsync(() => button.IsEnabled, "the answer");

        Assert.Same(button, seen.Asked());
    });

    [Fact]
    public Task The_program_says_its_version_and_opens_the_folder_of_the_log() => ProgramStage.RunAsync(stage =>
    {
        var opened = 0;
        var seen = Open(stage, "Program", () => opened++);
        Assert.Contains("Sürüm 1.2.3", seen.Texts);

        seen.Press("Günlük klasörünü aç");

        Assert.Equal(1, opened);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_copy_without_our_key_says_that_it_does_not_update_itself_and_has_no_button_for_it() => ProgramStage.RunAsync(stage =>
    {
        stage.Updates.Begin();
        var seen = Open(stage, "Program");

        Assert.Contains("Bu kopya kendini güncellemez.", seen.Texts);
        Assert.DoesNotContain(seen.Texts, text => text.StartsWith("Son denetim", StringComparison.Ordinal));
        Assert.Equal(["Günlük klasörünü aç", "Kapat"], seen.Buttons);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_program_says_what_came_of_the_last_check_and_when_that_was() => ProgramStage.RunAsync(async stage =>
    {
        using var trial = new UpdateTrial();
        stage.Trial = trial;
        trial.Offer(UpdateTrial.Installed);
        var seen = Open(stage, "Program");
        Assert.Contains("Henüz denetlenmedi.", seen.Texts);

        seen.Press("Şimdi denetle");
        Assert.Contains(ProgramTexts.Asking, seen.Texts);
        // Switched off it would lose the keyboard. Pressed again it asks nothing twice.
        seen.Press("Şimdi denetle");
        await ProgramStage.UntilAsync(() => !stage.Updates.IsChecking, "the answer");
        Assert.Equal(["releases.win.json", "releases.win.json.sig"], trial.Server.Requests);

        Assert.Contains("Program sunucuyla aynı sürümde.", seen.Texts);
        Assert.Contains(UpdateTexts.LastChecked(stage.Updates.LastChecked!.Value), seen.Texts);
        Assert.Equal("Son denetim: 02.01.2027 09:05", UpdateTexts.LastChecked(new DateTimeOffset(2027, 1, 2, 9, 5, 0, TimeSpan.Zero)));
    });

    [Fact]
    public Task Once_closed_the_window_hears_nothing_of_the_checks_any_more() => ProgramStage.RunAsync(async stage =>
    {
        using var trial = new UpdateTrial();
        stage.Trial = trial;
        var seen = Open(stage, "Program");
        seen.Press("Kapat");

        stage.Updates.Begin();
        await ProgramStage.UntilAsync(() => stage.Updates.LastChecked is not null, "the answer");

        Assert.Contains("Henüz denetlenmedi.", seen.Texts);
    });

    [Theory]
    [InlineData("releases.win.json.sig", "Güncelleme reddedildi: imzası yok.")]
    [InlineData("releases.win.json", "Sunucuda masaüstü paketi yok.")]
    public Task What_was_refused_is_said_in_words_while_the_window_is_open(string missing, string reason) => ProgramStage.RunAsync(async stage =>
    {
        using var trial = new UpdateTrial();
        stage.Trial = trial;
        trial.Offer(UpdateTrial.Newer);
        trial.Server.Files.Remove(missing, out _);
        var seen = Open(stage, "Program");

        // The check is the program's own, nobody has pressed anything.
        stage.Updates.Begin();

        await ProgramStage.UntilAsync(() => seen.Texts.Contains(reason), "the reason");
        Assert.DoesNotContain(ProgramTexts.Asking, seen.Texts);
    });

    [Fact]
    public Task How_far_a_download_is_is_seen_there_too_also_when_it_has_begun_before() => ProgramStage.RunAsync(async stage =>
    {
        using var trial = new UpdateTrial();
        stage.Trial = trial;
        var package = trial.Offer(UpdateTrial.Newer);
        var (more, rest) = (new TaskCompletionSource(), new TaskCompletionSource());
        trial.Server.Before = async (name, answer) =>
        {
            if (name != UpdateTrial.NameOf(UpdateTrial.Newer))
            {
                return false;
            }

            await FeedServer.WriteHeadAsync(answer, "200 OK", $"Content-Length: {package.Length}");
            await answer.WriteAsync(package.AsMemory(0, 600 * 1024));
            // Not over the thread of the window, which stands still below.
            await more.Task.ConfigureAwait(false);
            await answer.WriteAsync(package.AsMemory(600 * 1024, 500 * 1024));
            await rest.Task;
            await answer.WriteAsync(package.AsMemory(1100 * 1024));
            return true;
        };
        stage.Updates.Begin();
        await ProgramStage.UntilAsync(() => stage.Updates.Status.Percent == 40, "the percentage");

        var seen = Open(stage, "Program");
        Assert.Contains("Yeni sürüm indiriliyor… %40", seen.Texts);

        // The next step is seen, and no screen reader says each of a hundred.
        var note = seen.All<Note>().Single(note => note.Text.Length > 0);
        more.SetResult();
        Assert.True(SpinWait.SpinUntil(() => stage.Updates.Status.Percent > 40, TimeSpan.FromSeconds(20)));
        ScreenReader.Listens(stage.Updates.PutOff);
        Assert.Contains("Yeni sürüm indiriliyor… %80", seen.Texts);
        Assert.False(ScreenReader.Heard(note));
        rest.SetResult();

        await ProgramStage.UntilAsync(() => seen.Texts.Contains("Yeni sürüm hazır: 2027.101.903. Program yeniden başlatılınca kurulur."), "the version");
    });

    [Fact]
    public Task A_version_that_did_not_come_into_place_is_said_so() => ProgramStage.RunAsync(async stage =>
    {
        using var trial = new UpdateTrial();
        stage.Trial = trial;
        trial.Offer(UpdateTrial.Newer);
        var before = trial.Start();
        await before.CheckAsync();
        Assert.True(before.TryRestart([]));
        var seen = Open(stage, "Program");

        stage.Updates.Begin();

        await ProgramStage.UntilAsync(
            () => seen.Texts.Contains(
                "2027.101.903 sürümü geçen sefer kurulamadı. Program yeniden başlatılarak bir kez daha denenebilir. Yine kurulamazsa yardım eden kişiye günlük dosyaları gerekir."),
            "the sentence");
    });

    /// <summary>The strip goes on saying that it is ready.</summary>
    [Fact]
    public Task A_version_that_is_ready_is_said_also_when_the_server_is_away_afterwards() => ProgramStage.RunAsync(async stage =>
    {
        using var trial = new UpdateTrial();
        stage.Trial = trial;
        trial.Offer(UpdateTrial.Newer);
        stage.Updates.Begin();
        await ProgramStage.UntilAsync(() => stage.Updates is { ReadyVersion: not null, IsChecking: false }, "the version");
        trial.Server.Before = (_, _) => Task.FromResult(true);
        var seen = Open(stage, "Program");

        seen.Press("Şimdi denetle");

        await ProgramStage.UntilAsync(
            () => seen.Texts.Contains(
                "Yeni sürüm hazır: 2027.101.903. Program yeniden başlatılınca kurulur." + Environment.NewLine
                + "Son denetimin sonucu: Güncelleme alınamadı: sunucuya ulaşılamadı ya da bağlantı kesildi."),
            "both");
    });

    [Fact]
    public Task An_answer_after_the_window_was_closed_changes_no_server() => ProgramStage.RunAsync(async stage =>
    {
        var answer = new TaskCompletionSource<HttpResponseMessage?>();
        stage.Server.Answer = (_, _) => answer.Task;
        var window = new SettingsWindow(stage.Core, stage.Questions, "1.2.3", stage.Updates, () => { });
        var seen = Seen.In(window);
        seen.The<TextBox>().Text = "baska-sunucu.ornek";

        seen.Press("Bağlan");
        window.Close();
        answer.SetResult(Core.FakeServer.Json(new { status = "ok" }));
        await Task.Delay(100);

        Assert.Null(window.NewServer);
    });

    private static Seen Open(ProgramStage stage, string? section = null, Action? openLog = null)
    {
        var seen = Seen.In(new SettingsWindow(stage.Core, stage.Questions, "1.2.3", stage.Updates, openLog ?? (() => { })));
        if (section is not null)
        {
            Choose(seen, section);
        }

        return seen;
    }

    /// <summary>What stands in the window, without it: in a window that is not opened no part can take the keyboard.</summary>
    private static Seen Inside(ProgramStage stage, string section)
    {
        var window = new SettingsWindow(stage.Core, stage.Questions, "1.2.3", stage.Updates, () => { });
        var inside = (FrameworkElement)window.Content;
        window.Content = null;
        var seen = new Seen(inside);
        Choose(seen, section);
        seen.Asked();
        return seen;
    }

    private static void Choose(Seen seen, string section)
    {
        var list = seen.The<ListBox>();
        list.SelectedItem = list.Items.Cast<object>().Single(item => item.ToString() == section);
    }
}
