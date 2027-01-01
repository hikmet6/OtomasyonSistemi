using System.Diagnostics;
using Otomasyon.Desktop.Core.Tabs;

namespace Otomasyon.Desktop.Tests;

/// <summary>Both projects of the desktop app load. Nothing is shown.</summary>
public sealed class ProgramTests
{
    [Theory]
    [InlineData(typeof(MainWindow))]
    [InlineData(typeof(ITabFrame))]
    public void Every_type_of_a_project_loads(Type one) => Assert.Contains(one, one.Assembly.GetTypes());

    [Fact]
    public void Windows_lists_the_program_under_its_name()
    {
        var program = FileVersionInfo.GetVersionInfo(typeof(MainWindow).Assembly.Location);

        Assert.Equal(("Otomasyon", "Otomasyon"), (program.FileDescription, program.ProductName));
    }

    [Fact]
    public async Task The_window_bears_the_name_of_the_program() => Assert.Equal("Otomasyon", await OnWindowThreadAsync(() => new MainWindow().Title));

    /// <summary>A window can only be made on a single-threaded apartment, which no thread of the test runner is.</summary>
    private static Task<T> OnWindowThreadAsync<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                done.SetResult(work());
            }
            catch (Exception exception)
            {
                done.SetException(exception);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }
}
