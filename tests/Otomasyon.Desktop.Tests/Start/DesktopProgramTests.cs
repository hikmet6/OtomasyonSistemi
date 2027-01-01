using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Otomasyon.Desktop.Start;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Tests.Look;
using Otomasyon.Desktop.Tests.Windows;

namespace Otomasyon.Desktop.Tests.Start;

/// <summary>The start in its order, and what stands on the screen when it does not get to its end. No window is opened, and no browser made.</summary>
public sealed class DesktopProgramTests
{
    private static readonly Uri Packaged = new("https://paket.ornek/");

    [Fact]
    public Task A_start_ends_with_the_main_window_and_the_browser_is_asked_for_at_once() => RunAsync(run =>
    {
        run.Program.Start();

        var window = Assert.IsType<MainWindow>(Assert.Single(run.Shown));
        Assert.Equal((1, 0), (run.Browsers, run.Ends));
        Assert.Contains(ProgramTexts.ServerText, Seen.In(window).Texts);
        Assert.NotEmpty(run.Folder.Files("Gunluk"));
    });

    [Fact]
    public Task The_server_of_the_package_is_taken_without_a_question_but_never_over_one_that_was_given() => RunAsync(run =>
    {
        run.Program.Start();
        Assert.Contains("Giriş", Seen.In(run.Shown[0]).Texts);
        run.Program.Dispose();

        var settings = Assert.Single(Directory.GetFiles(run.Folder.Path, "*.json"));
        Assert.Contains("paket.ornek", File.ReadAllText(settings));
        File.WriteAllText(settings, File.ReadAllText(settings).Replace("paket.ornek", "baska.ornek"));
        run.Program.Start();
        run.Program.Dispose();
        Assert.Contains("baska.ornek", File.ReadAllText(settings));
    }, Packaged);

    [Fact]
    public Task Words_it_does_not_know_stand_in_the_log() => RunAsync(async run =>
    {
        run.Program.Start();
        run.Program.Dispose();

        Assert.Contains("--bilinmeyen", await File.ReadAllTextAsync(run.Folder.Of("Gunluk", run.Folder.Files("Gunluk")[0])));
    }, arguments: ["--bilinmeyen"]);

    /// <summary>A file where the folder should be: nothing can be made in it.</summary>
    [Fact]
    public Task Without_its_folder_it_says_so_and_goes_on_when_that_is_mended() => RunAsync(run =>
    {
        File.WriteAllText(run.Data, "");
        run.Program.Start();
        var problem = Assert.IsType<ProblemWindow>(Assert.Single(run.Shown));
        var seen = Seen.In(problem);
        Assert.Equal(ProgramTexts.DataFolder, seen.Texts[0]);
        Assert.Contains(run.Data, seen.Texts[1]);

        File.Delete(run.Data);
        seen.Press("Yeniden dene");

        Assert.IsType<MainWindow>(run.Shown[1]);
        Assert.Equal(0, run.Ends);
    }, inFolder: "veri");

    [Fact]
    public Task Closing_what_says_the_problem_ends_the_program() => RunAsync(run =>
    {
        File.WriteAllText(run.Data, "");
        run.Program.Start();

        Seen.In(run.Shown[0]).Press("Kapat");

        Assert.Equal((1, 1), (run.Shown.Count, run.Ends));
    }, inFolder: "veri");

    [Theory]
    [InlineData(DataFolderProblem.NoRight, ProgramTexts.FolderNoRight)]
    [InlineData(DataFolderProblem.DiskFull, ProgramTexts.FolderDiskFull)]
    [InlineData(DataFolderProblem.NotThere, ProgramTexts.FolderNotThere)]
    public void Each_problem_of_the_folder_has_its_sentence_and_names_the_folder(DataFolderProblem problem, string text)
    {
        var said = Problem.Of(problem, @"D:\Veri").Text;

        Assert.StartsWith(text, said);
        Assert.EndsWith(@"D:\Veri", said);
    }

    [Fact]
    public Task What_nobody_thought_of_has_a_screen_too_and_leaves_nothing_in_the_way_of_the_next_try() => RunAsync(run =>
    {
        run.Failure = new InvalidOperationException("bozuk");
        run.Program.Start();
        var seen = Seen.In(run.Shown[0]);
        Assert.Equal(ProgramTexts.NotStarted, seen.Texts[0]);

        run.Failure = null;
        seen.Press("Yeniden dene");

        Assert.IsType<MainWindow>(run.Shown[1]);
    });

    [Fact]
    public async Task Where_it_is_open_already_the_first_one_is_shown_and_the_second_ends_without_a_window()
    {
        using var folder = new TempFolder();
        using var other = new UiThread();
        var calls = 0;
        using var first = SingleInstance.Start(folder.Path, out _)!;
        first.Answer(other.Dispatcher, () => ++calls > 0);

        await LookThread.RunAsync(() =>
        {
            using var run = new Run(folder, folder.Path, null, []);
            run.Program.Start();

            Assert.Equal((0, 1), (run.Shown.Count, run.Ends));
        });
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(OtherInstance.NoAnswer, ProgramTexts.OpenWithoutAnswer)]
    [InlineData(OtherInstance.NoRight, ProgramTexts.OpenAsAdministrator)]
    public Task Where_the_first_one_did_not_come_to_the_front_the_person_hears_why_and_can_try_again(OtherInstance other, string said) => RunAsync(run =>
    {
        run.Other = other;
        run.Program.Start();

        var seen = Seen.In(Assert.IsType<ProblemWindow>(Assert.Single(run.Shown)));
        Assert.Equal([ProgramTexts.OpenAlready, said], seen.Texts.Take(2));
        Assert.Equal(0, run.Ends);

        run.Other = null;
        seen.Press("Yeniden dene");
        Assert.IsType<MainWindow>(run.Shown[1]);
    });

    [Fact]
    public Task The_program_ends_with_its_window() => RunAsync(async run =>
    {
        run.Program.Start();

        run.Shown[0].Close();

        await ProgramStage.UntilAsync(() => run.Ends == 1, "the end");
    });

    [Fact]
    public Task An_error_in_any_handler_is_said_once_and_the_program_goes_on() => RunAsync(async run =>
    {
        run.Program.Start();
        var seen = Seen.In(run.Shown[0]);

        for (var i = 0; i < 3; i++)
        {
            _ = Dispatcher.CurrentDispatcher.BeginInvoke(() => throw new InvalidOperationException("bozuk"));
        }

        await ProgramStage.UntilAsync(() => seen.Texts.Contains(ProgramTexts.SomethingWentWrong), "the sentence");
        Assert.Single(seen.Texts, text => text == ProgramTexts.SomethingWentWrong);
        Assert.Contains("Bağlan", seen.Buttons);
    });

    private static Task RunAsync(Action<Run> test, Uri? packaged = null, string[]? arguments = null, string inFolder = "") =>
        RunAsync(run =>
        {
            test(run);
            return Task.CompletedTask;
        }, packaged, arguments, inFolder);

    private static Task RunAsync(Func<Run, Task> test, Uri? packaged = null, string[]? arguments = null, string inFolder = "") => LookThread.RunAsync(async () =>
    {
        using var folder = new TempFolder();
        using var run = new Run(folder, folder.Of(inFolder), packaged, arguments ?? []);
        await test(run);
    });

    private sealed class Run : IDisposable
    {
        public Run(TempFolder folder, string data, Uri? packaged, string[] arguments)
        {
            (Folder, Data) = (folder, data);
            Program = new DesktopProgram(new Surroundings
            {
                Arguments = ["--veri", data, .. arguments],
                PackagedServer = packaged,
                TakePlace = (string place, out OtherInstance? other) => (other = Other) is null ? SingleInstance.Start(place, out other) : null,
                MakeBrowser = _ =>
                {
                    Browsers++;
                    return Task.CompletedTask;
                },
                Show = (window, _) =>
                {
                    if (window is MainWindow && Failure is { } failure)
                    {
                        throw failure;
                    }

                    Shown.Add(window);
                },
                ShowOver = (_, _) => { },
                End = () => Ends++,
            });
        }

        public TempFolder Folder { get; }

        public string Data { get; }

        public DesktopProgram Program { get; }

        public List<Window> Shown { get; } = [];

        public int Browsers { get; private set; }

        public int Ends { get; private set; }

        public Exception? Failure { get; set; }

        /// <summary>What became of a first program that has the folder; null asks Windows.</summary>
        public OtherInstance? Other { get; set; }

        public void Dispose() => Program.Dispose();
    }
}
