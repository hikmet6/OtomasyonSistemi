using System.Windows.Controls;
using Otomasyon.Desktop.Settings;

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
    public Task An_answer_after_the_window_was_closed_changes_no_server() => ProgramStage.RunAsync(async stage =>
    {
        var answer = new TaskCompletionSource<HttpResponseMessage?>();
        stage.Server.Answer = (_, _) => answer.Task;
        var window = new SettingsWindow(stage.Core, stage.Questions, "1.2.3", () => { });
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
        var seen = Seen.In(new SettingsWindow(stage.Core, stage.Questions, "1.2.3", openLog ?? (() => { })));
        if (section is not null)
        {
            var list = seen.The<ListBox>();
            list.SelectedItem = list.Items.Cast<object>().Single(item => item.ToString() == section);
        }

        return seen;
    }
}
