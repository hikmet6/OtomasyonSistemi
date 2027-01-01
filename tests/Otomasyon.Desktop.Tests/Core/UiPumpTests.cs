namespace Otomasyon.Desktop.Tests.Core;

public sealed class UiPumpTests
{
    /// <summary>A read that was under way when its test ended comes back to the thread of that test. Thrown there, it would end all other tests with it.</summary>
    [Fact]
    public async Task What_comes_when_the_test_is_over_is_dropped()
    {
        var ui = new UiPump();
        var thread = SynchronizationContext.Current;
        await ui.RunAsync(() =>
        {
            thread = SynchronizationContext.Current;
            return Task.CompletedTask;
        });
        ui.Dispose();

        thread!.Post(_ => { }, null);
        ui.Post(() => { });
    }
}
