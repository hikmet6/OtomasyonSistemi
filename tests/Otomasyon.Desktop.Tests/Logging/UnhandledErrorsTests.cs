using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Logging;
using Otomasyon.Desktop.Tests.Start;
using Otomasyon.Desktop.Tests.Windows;

namespace Otomasyon.Desktop.Tests.Logging;

public sealed class UnhandledErrorsTests : IDisposable
{
    private readonly UiThread ui = new();
    private readonly RecordingLogger<UnhandledErrors> logger = new();
    private readonly ManualClock clock = new();
    private readonly UnhandledErrors errors;
    private int raised;

    /// <summary>The errors of this test. Without an exception stand the lost tasks of the whole process, those of tests that run beside this one too.</summary>
    private List<(LogLevel Level, string Message, Exception? Exception)> Own => [.. logger.Entries.Where(entry => entry.Exception is not null)];

    public UnhandledErrorsTests()
    {
        errors = new UnhandledErrors(ui.Dispatcher, logger, () => { }, clock);
        errors.Raised += () =>
        {
            Assert.Equal(ui.Dispatcher.Thread, Thread.CurrentThread);
            raised++;
        };
    }

    public void Dispose()
    {
        ui.Dispose();
        errors.Dispose();
    }

    [Theory]
    [InlineData("posted")]
    [InlineData("async")]
    public void After_an_error_on_the_thread_of_the_window_the_program_goes_on_and_one_event_is_raised(string how)
    {
        ui.Dispatcher.BeginInvoke(how == "posted" ? () => throw new InvalidOperationException("deneme") : Later);
        ui.Settle();

        Assert.Equal(1, raised);
        var (level, _, exception) = Assert.Single(Own);
        Assert.Equal((LogLevel.Error, "deneme"), (level, exception!.Message));
        Assert.Equal(5, ui.Run(() => 2 + 3));

        static async void Later()
        {
            await Task.Yield();
            throw new InvalidOperationException("deneme");
        }
    }

    /// <summary>What the listener shows is what fails, now or when the window draws it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_error_raised_while_an_error_is_shown_does_not_go_round_in_a_circle(bool atOnce)
    {
        errors.Raised += () =>
        {
            if (raised > 10)
            {
                return; // A circle it is then, and the test has to end.
            }

            if (atOnce)
            {
                throw new InvalidOperationException("gösterilemedi");
            }

            ui.Dispatcher.BeginInvoke(() => throw new InvalidOperationException("gösterilemedi"));
        };

        ui.Dispatcher.BeginInvoke(() => throw new InvalidOperationException("ilk"));
        ui.Settle();

        Assert.Equal(1, raised);
        Assert.Equal(["ilk", "gösterilemedi"], Own.Select(entry => entry.Exception!.Message));
    }

    [Fact]
    public void A_later_error_is_shown_again_and_one_that_comes_at_once_is_only_logged()
    {
        foreach (var after in new[] { 0, 1999, 1, 1999, 2000 })
        {
            clock.Advance(TimeSpan.FromMilliseconds(after));
            ui.Dispatcher.BeginInvoke(() => throw new InvalidOperationException("deneme"));
            ui.Settle();
        }

        // At 0, 2000 and 5999 milliseconds.
        Assert.Equal((3, 5), (raised, Own.Count));
    }

    /// <summary>
    /// WPF tries a layout that failed again and again, as soon as there is nothing else to do. It does so without a window too, for everything that was laid out once.
    /// </summary>
    [Fact]
    public void A_part_of_the_window_that_cannot_be_laid_out_does_not_end_the_program()
    {
        ui.Run(() =>
        {
            var part = new Broken { IsStillWhole = true };
            part.Measure(new Size(100, 100));
            part.IsStillWhole = false;
            part.InvalidateMeasure();
        });
        for (var tries = 0; tries < 5; tries++)
        {
            // In line behind the next try, which has the same priority.
            ui.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle, TestContext.Current.CancellationToken);
        }

        Assert.Equal(1, raised);
        Assert.InRange(Own.Count, 5, int.MaxValue);
        Assert.All(Own, entry => Assert.Equal("çizilemez", entry.Exception!.Message));
    }

    [Fact]
    public void A_log_that_fails_does_not_end_the_program_either()
    {
        var other = 0;
        using var ofItsOwn = new UnhandledErrors(ui.Dispatcher, new FailingLogger(), () => { }, clock);
        ofItsOwn.Raised += () => other++;

        ui.Dispatcher.BeginInvoke(() => throw new InvalidOperationException("deneme"));
        ui.Settle();

        Assert.Equal((1, 1), (raised, other));
    }

    /// <summary>It may have been the work of a page, whose errors can quote what somebody typed: the log gets its kind and its place.</summary>
    [Fact]
    public async Task The_error_of_a_task_nobody_waited_for_is_logged_without_its_text()
    {
        Lose();

        using var late = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!logger.Entries.Any(IsLost))
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Task.Delay(20, late.Token);
        }

        var (level, message, exception) = logger.Entries.Single(IsLost);
        Assert.Equal((LogLevel.Error, null), (level, exception));
        Assert.Contains("System.InvalidOperationException", message, StringComparison.Ordinal);
        Assert.DoesNotContain("müşterinin", message, StringComparison.Ordinal);
        Assert.Equal(0, raised);

        static bool IsLost((LogLevel Level, string Message, Exception? Exception) entry) => entry.Message.Contains(nameof(Lose), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_error_on_another_thread_ends_the_program_and_stands_in_the_log_with_all_before_it()
    {
        using var temp = new TempFolder();
        using var program = new ChildProgram(LogProgram.Dies_of_an_error_nobody_caught, temp.Path);
        await program.EndAsync();

        var lines = LogReader.Lines(Directory.GetFiles(temp.Path, "*.log").Single());
        var last = Array.FindIndex(lines, line => line.Contains(" Critical ", StringComparison.Ordinal));
        Assert.Equal(5000, last);
        Assert.Equal("    System.InvalidOperationException: ölümcül", lines[last + 1]);
    }

    /// <summary>It is full exactly when something else goes wrong again and again, and that one line is what the log is opened for afterwards.</summary>
    [Fact]
    public async Task The_error_that_ends_the_program_stands_in_the_log_also_when_that_is_full()
    {
        using var temp = new TempFolder();
        using var program = new ChildProgram(LogProgram.Dies_while_its_log_is_full, temp.Path);
        await program.EndAsync();

        Assert.Contains("    System.InvalidOperationException: ölümcül", LogReader.Lines(Directory.GetFiles(temp.Path, "*.log").Single()));
    }

    [Fact]
    public void After_its_end_it_hears_nothing()
    {
        errors.Dispose();
        bool? handled = null;
        ui.Dispatcher.UnhandledException += (_, e) => (handled, e.Handled) = (e.Handled, true);

        ui.Dispatcher.BeginInvoke(() => throw new InvalidOperationException("deneme"));
        ui.Settle();

        Assert.Equal((false, 0), (handled, Own.Count));
    }

    /// <summary>Of its own, so no variable of the test keeps the task alive.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Lose()
    {
        _ = FailAsync();

        static async Task FailAsync()
        {
            await Task.Yield();
            throw new InvalidOperationException("müşterinin adı");
        }
    }

    private sealed class Broken : FrameworkElement
    {
        public bool IsStillWhole { get; set; }

        protected override Size MeasureOverride(Size availableSize) => IsStillWhole ? default : throw new InvalidOperationException("çizilemez");
    }

    private sealed class FailingLogger : ILogger<UnhandledErrors>
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            throw new NotSupportedException();
    }
}
