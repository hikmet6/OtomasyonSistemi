using Otomasyon.Desktop.Start;
using Otomasyon.Desktop.Tests.Windows;

namespace Otomasyon.Desktop.Tests.Start;

/// <summary>
/// Two programs are two calls of <see cref="SingleInstance.Start"/> here: to Windows both are the same, two holders of one name. Where one has to die, it is a
/// program of its own (<see cref="SingleInstanceProgram"/>).
/// </summary>
public sealed class SingleInstanceTests : IDisposable
{
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(5);

    private readonly TempFolder temp = new();
    private readonly UiThread ui = new();

    public void Dispose()
    {
        ui.Dispose();
        temp.Dispose();
    }

    [Fact]
    public void The_first_start_has_the_folder_to_itself()
    {
        using var first = SingleInstance.Start(temp.Path);

        Assert.NotNull(first);
    }

    [Fact]
    public void A_second_start_has_the_first_show_itself_on_the_thread_of_its_window_and_ends()
    {
        using var first = SingleInstance.Start(temp.Path);
        var shownOn = new List<Thread>();
        first!.Answer(ui.Dispatcher, () =>
        {
            shownOn.Add(Thread.CurrentThread);
            return true;
        });

        Assert.Null(SingleInstance.Start(temp.Path));
        Assert.Null(SingleInstance.Start(temp.Path));

        Assert.Equal([ui.Dispatcher.Thread, ui.Dispatcher.Thread], shownOn);
    }

    [Theory]
    [InlineData("VERI KLASÖRÜ")]
    [InlineData(@"Veri Klasörü\")]
    [InlineData(@"baska\..\Veri Klasörü")]
    [InlineData("./Veri Klasörü")]
    public void The_folder_in_another_spelling_is_the_same_folder(string spelling)
    {
        Directory.CreateDirectory(temp.Of("Veri Klasörü"));
        using var first = SingleInstance.Start(temp.Of("Veri Klasörü"));
        first!.Answer(ui.Dispatcher, () => true);

        Assert.Null(SingleInstance.Start(temp.Of(spelling)));
    }

    [Fact]
    public void The_folder_through_a_link_is_the_same_folder()
    {
        Directory.CreateDirectory(temp.Of("Veri Klasörü"));
        using var link = new Junction(temp.Of("kavsak"), temp.Of("Veri Klasörü"));
        using var first = SingleInstance.Start(temp.Of("Veri Klasörü"));
        first!.Answer(ui.Dispatcher, () => true);

        Assert.Null(SingleInstance.Start(temp.Of("kavsak")));
    }

    [Fact]
    public void Another_folder_has_a_program_of_its_own()
    {
        Directory.CreateDirectory(temp.Of("deneme"));
        using var first = SingleInstance.Start(temp.Path);
        using var other = SingleInstance.Start(temp.Of("deneme"));

        Assert.NotNull(other);
    }

    [Fact]
    public async Task A_second_start_while_the_first_has_no_window_yet_is_answered_when_it_has_one()
    {
        using var first = SingleInstance.Start(temp.Path);
        var second = Task.Run(() => SingleInstance.Start(temp.Path), TestContext.Current.CancellationToken);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.False(second.IsCompleted);

        var shown = 0;
        first!.Answer(ui.Dispatcher, () =>
        {
            shown++;
            return true;
        });

        Assert.Null(await second.WaitAsync(Soon, TestContext.Current.CancellationToken));
        Assert.Equal(1, shown);
    }

    [Fact]
    public async Task While_the_first_is_closing_the_second_waits_and_takes_its_place()
    {
        var first = SingleInstance.Start(temp.Path);
        var asked = new TaskCompletionSource();
        first!.Answer(ui.Dispatcher, () =>
        {
            asked.TrySetResult();
            return false;
        });
        var second = Task.Run(() => SingleInstance.Start(temp.Path), TestContext.Current.CancellationToken);
        await asked.Task.WaitAsync(Soon, TestContext.Current.CancellationToken);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.False(second.IsCompleted);

        first.Dispose();

        using var next = await second.WaitAsync(Soon, TestContext.Current.CancellationToken);
        Assert.NotNull(next);
    }

    [Fact]
    public async Task A_program_that_was_killed_leaves_nothing_that_blocks()
    {
        using var first = new ChildProgram(typeof(SingleInstanceProgram), nameof(SingleInstanceProgram.Shows_itself_until_it_is_killed), temp.Path);
        await first.HearAsync("hazir");
        Assert.Null(SingleInstance.Start(temp.Path));
        Assert.True(File.Exists(temp.Of("gosterildi")));

        await first.KillAsync();

        using var next = SingleInstance.Start(temp.Path);
        Assert.NotNull(next);
    }

    [Fact]
    public async Task A_first_that_dies_while_a_second_waits_for_it_gives_its_place_away()
    {
        using var first = new ChildProgram(typeof(SingleInstanceProgram), nameof(SingleInstanceProgram.Never_answers), temp.Path);
        await first.HearAsync("hazir");
        var second = Task.Run(() => SingleInstance.Start(temp.Path), TestContext.Current.CancellationToken);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.False(second.IsCompleted);

        await first.KillAsync();

        using var next = await second.WaitAsync(Soon, TestContext.Current.CancellationToken);
        Assert.NotNull(next);
    }
}
