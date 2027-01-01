using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Otomasyon.Desktop.Windows;

namespace Otomasyon.Desktop.Tests.Windows;

public sealed class InFrontTests(UiThread ui) : IClassFixture<UiThread>
{
    [Theory(Explicit = true)]
    [InlineData(WindowState.Normal)]
    [InlineData(WindowState.Maximized)]
    public void It_comes_out_of_the_taskbar_as_it_went_in(WindowState before)
    {
        var window = ui.Run(() =>
        {
            var main = new Window { WindowState = before };
            main.Show();
            main.WindowState = WindowState.Minimized;
            return main;
        });
        ui.Settle();

        ui.Run(() => InFront.Bring(window));
        ui.Settle();

        Assert.Equal((before, true), ui.Run(() => (window.WindowState, window.IsActive)));
        ui.Run(window.Close);
    }

    [Fact(Explicit = true)]
    public void One_that_is_only_behind_others_comes_before_them()
    {
        var (window, other) = ui.Run(() =>
        {
            var main = new Window();
            main.Show();
            var second = new Window();
            second.Show();
            return (main, second);
        });
        ui.Settle();
        Assert.True(ui.Run(() => other.IsActive));

        Assert.True(Brings(window, toFront: window));

        ui.Run(other.Close);
        ui.Run(window.Close);
    }

    /// <summary>The window itself takes no keys while the question waits: brought forward alone, the program would look frozen.</summary>
    [Fact(Explicit = true)]
    public void A_question_that_is_open_over_it_comes_with_it()
    {
        var (window, question, other) = ui.Run(() =>
        {
            var main = new Window();
            main.Show();
            return (main, new Window { Owner = main }, new Window());
        });
        ui.Dispatcher.BeginInvoke(() => question.ShowDialog());
        ui.Settle();
        ui.Run(other.Show);
        ui.Settle();
        Assert.True(ui.Run(() => other.IsActive));

        Assert.True(Brings(window, toFront: question));

        ui.Run(question.Close);
        ui.Run(other.Close);
        ui.Run(window.Close);
    }

    /// <summary>
    /// Not one call alone: on this desktop, which is never the one in use, Windows now and then leaves the call without any effect for a moment, also when nothing
    /// else runs in the program.
    /// </summary>
    private bool Brings(Window window, Window toFront)
    {
        for (var clock = Stopwatch.StartNew(); clock.Elapsed < TimeSpan.FromSeconds(10); Thread.Sleep(100))
        {
            ui.Run(() => InFront.Bring(window));
            ui.Settle();
            if (ui.Run(() => toFront.IsActive))
            {
                return true;
            }
        }

        return false;
    }
}
