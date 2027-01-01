using System.Windows;
using System.Windows.Threading;
using Otomasyon.Desktop.Windows;

namespace Otomasyon.Desktop.Tests.Windows;

public sealed class InFrontTests(UiThread ui) : IClassFixture<UiThread>
{
    [Theory]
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

    [Fact]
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

        ui.Run(() => InFront.Bring(window));
        ui.Settle();

        Assert.Equal((true, false), ui.Run(() => (window.IsActive, other.IsActive)));
        ui.Run(other.Close);
        ui.Run(window.Close);
    }

    /// <summary>The window itself takes no keys while the question waits: brought forward alone, the program would look frozen.</summary>
    [Fact]
    public void A_question_that_is_open_over_it_comes_with_it()
    {
        var inFront = ui.Run(() =>
        {
            var main = new Window();
            main.Show();
            var other = new Window();
            var question = new Window { Owner = main };
            var active = false;
            question.Loaded += (_, _) => question.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
            {
                other.Show();
                InFront.Bring(main);
                active = question.IsActive;
                question.Close();
            });
            question.ShowDialog();
            other.Close();
            main.Close();
            return active;
        });

        Assert.True(inFront);
    }
}
