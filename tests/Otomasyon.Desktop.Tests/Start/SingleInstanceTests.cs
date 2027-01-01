using System.Collections.Concurrent;
using System.Security.AccessControl;
using System.Security.Principal;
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
        using var first = SingleInstance.Start(temp.Path, out _);

        Assert.NotNull(first);
    }

    [Fact]
    public void A_second_start_has_the_first_show_itself_on_the_thread_of_its_window_and_ends()
    {
        using var first = SingleInstance.Start(temp.Path, out var none);
        var shownOn = new List<Thread>();
        first!.Answer(ui.Dispatcher, () =>
        {
            shownOn.Add(Thread.CurrentThread);
            return true;
        });

        Assert.Null(SingleInstance.Start(temp.Path, out var other));
        Assert.Null(SingleInstance.Start(temp.Path, out var again));

        Assert.Equal([ui.Dispatcher.Thread, ui.Dispatcher.Thread], shownOn);
        Assert.Equal([null, OtherInstance.Shown, OtherInstance.Shown], [none, other, again]);
    }

    /// <summary>To Windows the person is at the second. Until that one lets it, the first would stay behind the other windows.</summary>
    [Fact]
    public void A_second_start_lets_the_first_come_to_the_front_before_it_calls_it()
    {
        var order = new ConcurrentQueue<string>();
        using var first = Start("first");
        first!.Answer(ui.Dispatcher, () =>
        {
            order.Enqueue("shown");
            return true;
        });

        Assert.Null(Start("second"));

        Assert.Equal(["second lets -1", "shown"], order); // ASFW_ANY: it does not know the other one's number.

        SingleInstance? Start(string who) => SingleInstance.Start(temp.Path, Soon, program =>
        {
            Thread.Sleep(100); // Time enough for a first that was called too early.
            order.Enqueue($"{who} lets {program}");
            return true;
        }, out _);
    }

    /// <summary>Nothing came to the front then, and the person who started the program has to hear of it.</summary>
    [Fact]
    public void A_first_that_does_not_answer_is_told_from_one_that_did()
    {
        using var first = SingleInstance.Start(temp.Path, out _);

        Assert.Null(SingleInstance.Start(temp.Path, TimeSpan.FromMilliseconds(200), _ => true, out var other));

        Assert.Equal(OtherInstance.NoAnswer, other);
    }

    /// <summary>What an administrator's program makes is closed to one without his rights. Here it is closed to everybody, which looks the same to the second.</summary>
    [Fact]
    public void A_first_that_runs_as_administrator_is_told_from_one_that_did_not_answer()
    {
        using var place = MutexAcl.Create(true, $@"Local\Otomasyon.Desktop.{FolderIdentity.Of(temp.Path)}.place", out _, Closed());

        Assert.Null(SingleInstance.Start(temp.Path, out var other));

        Assert.Equal(OtherInstance.NoRight, other);

        static MutexSecurity Closed()
        {
            var security = new MutexSecurity();
            security.AddAccessRule(new MutexAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), MutexRights.FullControl, AccessControlType.Deny));
            return security;
        }
    }

    [Theory]
    [InlineData("VERI KLASÖRÜ")]
    [InlineData(@"Veri Klasörü\")]
    [InlineData(@"baska\..\Veri Klasörü")]
    [InlineData("./Veri Klasörü")]
    public void The_folder_in_another_spelling_is_the_same_folder(string spelling)
    {
        Directory.CreateDirectory(temp.Of("Veri Klasörü"));
        using var first = SingleInstance.Start(temp.Of("Veri Klasörü"), out _);
        first!.Answer(ui.Dispatcher, () => true);

        Assert.Null(SingleInstance.Start(temp.Of(spelling), out _));
    }

    [Fact]
    public void The_folder_through_a_link_is_the_same_folder()
    {
        Directory.CreateDirectory(temp.Of("Veri Klasörü"));
        using var link = new Junction(temp.Of("kavsak"), temp.Of("Veri Klasörü"));
        using var first = SingleInstance.Start(temp.Of("Veri Klasörü"), out _);
        first!.Answer(ui.Dispatcher, () => true);

        Assert.Null(SingleInstance.Start(temp.Of("kavsak"), out _));
    }

    [Fact]
    public void Given_back_twice_it_is_given_back_once()
    {
        var first = SingleInstance.Start(temp.Path, out _)!;

        first.Dispose();
        first.Dispose();

        using var next = SingleInstance.Start(temp.Path, out _);
        Assert.NotNull(next);
    }

    [Fact]
    public void Another_folder_has_a_program_of_its_own()
    {
        Directory.CreateDirectory(temp.Of("deneme"));
        using var first = SingleInstance.Start(temp.Path, out _);
        using var other = SingleInstance.Start(temp.Of("deneme"), out _);

        Assert.NotNull(other);
    }

    [Fact]
    public async Task A_second_start_while_the_first_has_no_window_yet_is_answered_when_it_has_one()
    {
        using var first = SingleInstance.Start(temp.Path, out _);
        var second = Task.Run(() => SingleInstance.Start(temp.Path, out _), TestContext.Current.CancellationToken);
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
        var first = SingleInstance.Start(temp.Path, out _);
        var asked = new TaskCompletionSource();
        first!.Answer(ui.Dispatcher, () =>
        {
            asked.TrySetResult();
            return false;
        });
        var second = Task.Run(() => SingleInstance.Start(temp.Path, out _), TestContext.Current.CancellationToken);
        await asked.Task.WaitAsync(Soon, TestContext.Current.CancellationToken);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.False(second.IsCompleted);

        first.Dispose();

        using var next = await second.WaitAsync(Soon, TestContext.Current.CancellationToken);
        Assert.NotNull(next);
    }

    /// <summary>The window is gone by then: there is nothing to show, and nobody may believe that something was shown.</summary>
    [Fact]
    public async Task A_call_that_still_waits_for_the_thread_of_the_window_when_the_first_ends_shows_nothing()
    {
        var first = SingleInstance.Start(temp.Path, out _)!;
        var shown = 0;
        first.Answer(ui.Dispatcher, () =>
        {
            shown++;
            return false;
        });
        using var isCalled = new ManualResetEventSlim();

        var second = ui.Run(() =>
        {
            ui.Dispatcher.Hooks.OperationPosted += (_, _) => isCalled.Set();
            var start = Task.Run(() => SingleInstance.Start(temp.Path, out _), TestContext.Current.CancellationToken);
            Assert.True(isCalled.Wait(Soon, TestContext.Current.CancellationToken));
            first.Dispose();
            return start;
        });

        using var next = await second.WaitAsync(Soon, TestContext.Current.CancellationToken);
        ui.Settle();
        Assert.NotNull(next);
        Assert.Equal(0, shown);
    }

    [Fact]
    public async Task A_program_that_was_killed_leaves_nothing_that_blocks()
    {
        using var first = new ChildProgram(SingleInstanceProgram.Shows_itself_until_it_is_killed, temp.Path);
        await first.HearAsync("hazir");
        Assert.Null(SingleInstance.Start(temp.Path, out _));
        Assert.True(File.Exists(temp.Of("gosterildi")));

        await first.KillAsync();

        using var next = SingleInstance.Start(temp.Path, out _);
        Assert.NotNull(next);
    }

    [Fact]
    public async Task A_first_that_dies_while_a_second_waits_for_it_gives_its_place_away()
    {
        using var first = new ChildProgram(SingleInstanceProgram.Never_answers, temp.Path);
        await first.HearAsync("hazir");
        var second = Task.Run(() => SingleInstance.Start(temp.Path, out _), TestContext.Current.CancellationToken);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.False(second.IsCompleted);

        await first.KillAsync();

        using var next = await second.WaitAsync(Soon, TestContext.Current.CancellationToken);
        Assert.NotNull(next);
    }
}
