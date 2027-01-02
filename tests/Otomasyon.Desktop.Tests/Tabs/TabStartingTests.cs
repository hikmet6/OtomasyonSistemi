using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Tests.Core;
using Otomasyon.Desktop.Tests.Look;

namespace Otomasyon.Desktop.Tests.Tabs;

/// <summary>What a tab says of the way to its page. Here the way ends before a browser is started, so there is no window and no web view.</summary>
public sealed class TabStartingTests
{
    [Fact]
    public Task A_tab_says_that_its_page_is_on_the_way_until_it_knows_better_and_again_when_it_is_loaded_anew() => LookThread.RunAsync(async () =>
    {
        using var folder = new TempFolder();
        using var logs = new TestLogs();
        // Where the browser's folder would be there is a file.
        var taken = Path.Combine(folder.Path, "tarayici");
        await File.WriteAllTextAsync(taken, "");
        await using var services = new ServiceCollection().AddSingleton<ILoggerFactory>(logs).AddLogging().AddTabViews()
            .AddSingleton(new CompanyLogo(new HttpClient())).BuildServiceProvider();
        var frame = new StageFrame();
        var view = new TabView(new WebEnvironment(taken, logs.CreateLogger<WebEnvironment>()), services, frame);
        var arrived = new TaskCompletionSource();
        var heard = new List<bool>();
        view.StartingChanged += () =>
        {
            heard.Add(view.IsStarting);
            frame.Heard.Add(view.IsStarting ? "on the way" : "not on the way");
            arrived.TrySetResult();
        };

        Assert.True(view.IsStarting);
        await arrived.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.NotNull(view.Problem);
        Assert.Equal([false], heard);

        // The same problem again is no news, but that it is not on the way any more is. Who asks twice gets one page.
        var loading = view.ReloadAsync();
        Assert.Same(loading, view.ReloadAsync());
        await loading;
        Assert.Equal([false, true, false], heard);
        // The tab hears of it first: what is said of the page from then on is not the old one's.
        Assert.Equal(["not on the way", "starts anew", "on the way", "not on the way"], frame.Heard);
        await view.CloseAsync();
    });
}
