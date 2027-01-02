using System.Windows;
using Otomasyon.Desktop.Windows;

namespace Otomasyon.Desktop.Tests.Windows;

/// <summary>All of them are explicit: only a window on the screen comes to the front there, and it takes the keyboard.</summary>
[Collection(Collection)]
public sealed class InFrontTests(UiThread ui) : IClassFixture<UiThread>
{
    /// <summary>The tests that show a window of their own one after another: only one of all windows can be the one in front.</summary>
    public const string Collection = "windows on the screen";

    [Theory(Explicit = true)]
    [InlineData(WindowState.Normal)]
    [InlineData(WindowState.Maximized)]
    public void It_comes_out_of_the_taskbar_as_it_went_in(WindowState before)
    {
        var window = ui.Run(() =>
        {
            var main = Trial();
            main.WindowState = before;
            main.Show();
            main.WindowState = WindowState.Minimized;
            return main;
        });
        ui.Settle();

        Bring(window);

        Assert.Equal((before, true), ui.Run(() => (window.WindowState, window.IsActive)));
        ui.Run(window.Close);
    }

    [Fact(Explicit = true)]
    public void One_that_is_only_behind_others_comes_before_them()
    {
        var (window, other) = ui.Run(() =>
        {
            var main = Trial();
            main.Show();
            var second = Trial();
            second.Show();
            return (main, second);
        });
        ui.Settle();
        Assert.True(ui.Run(() => other.IsActive));

        Bring(window);

        Assert.True(ui.Run(() => window.IsActive));
        ui.Run(other.Close);
        ui.Run(window.Close);
    }

    /// <summary>The window itself takes no keys while the question waits: brought forward alone, the program would look frozen.</summary>
    [Fact(Explicit = true)]
    public void A_question_that_is_open_over_it_comes_with_it()
    {
        var (window, question, other) = ui.Run(() =>
        {
            var (main, asked) = (Trial(), Trial());
            main.Show();
            asked.Owner = main;
            return (main, asked, Trial());
        });
        ui.Dispatcher.BeginInvoke(() => question.ShowDialog());
        ui.Settle();
        ui.Run(other.Show);
        ui.Settle();
        Assert.True(ui.Run(() => other.IsActive));

        Bring(window);

        Assert.True(ui.Run(() => question.IsActive));
        ui.Run(question.Close);
        ui.Run(other.Close);
        ui.Run(window.Close);
    }

    private void Bring(Window window)
    {
        ui.Run(() => InFront.Bring(window));
        ui.Settle();
    }

    private static Window Trial() => new() { Title = "Otomasyon denemesi", Width = 600, Height = 400 };
}
