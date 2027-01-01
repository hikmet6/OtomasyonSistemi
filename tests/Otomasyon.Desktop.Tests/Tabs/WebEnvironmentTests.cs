using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Tabs;

namespace Otomasyon.Desktop.Tests.Tabs;

/// <summary>The one browser behind all tabs: shared, made anew when it is gone, and moved to another folder when something holds the first.</summary>
[Collection(TabStage.Collection)]
public sealed class WebEnvironmentTests
{
    [Fact(Explicit = true)]
    public Task Everybody_shares_it_until_it_is_gone() => TabStage.RunAsync(async stage =>
    {
        var first = stage.Browser.GetAsync();
        Assert.Same(await first, await stage.Browser.GetAsync());

        stage.Browser.Ended(first);
        var second = stage.Browser.GetAsync();
        Assert.NotSame(await first, await second);
        Assert.Equal(stage.Folder, (await second).UserDataFolder);

        // Said again by every other tab of the same browser.
        stage.Browser.Ended(first);
        Assert.Same(await second, await stage.Browser.GetAsync());
    });

    /// <summary>The browser ends with its last tab; that is no failure, and nobody tells the environment.</summary>
    [Fact(Explicit = true)]
    public Task A_tab_opens_after_the_last_one_was_closed() => TabStage.RunAsync(async stage =>
    {
        var last = await stage.OpenDrawnAsync(new StageFrame());
        var browser = TabStage.BrowserOf(last);
        await stage.CloseAsync(last);
        await TabStage.EndedAsync(browser);

        var next = await stage.OpenDrawnAsync(new StageFrame("/gorevler"));

        Assert.NotEqual(browser, TabStage.BrowserOf(next));
        Assert.Null(next.Problem);
        Assert.Empty(stage.Log);
    });

    [Fact(Explicit = true)]
    public Task A_start_that_did_not_end_is_followed_by_one_in_the_other_folder() => TabStage.RunAsync(async stage =>
    {
        var first = stage.Browser.GetAsync();
        Assert.Equal(stage.Folder, (await first).UserDataFolder);

        stage.Browser.NotInTime(first);
        stage.Browser.NotInTime(first);
        var second = stage.Browser.GetAsync();
        Assert.Equal(stage.Folder + "-2", (await second).UserDataFolder);

        stage.Browser.NotInTime(second);
        Assert.Equal(stage.Folder, (await stage.Browser.GetAsync()).UserDataFolder);
        Assert.Equal(2, stage.Log.Count);
    });

    [Fact(Explicit = true)]
    public Task A_folder_that_cannot_be_written_is_said_and_tried_again() => TabStage.RunAsync(async stage =>
    {
        await File.WriteAllTextAsync(stage.Folder, "a file stands in its place");
        var refused = await Assert.ThrowsAsync<WebStartException>(stage.Browser.GetAsync);
        Assert.Equal(TabProblem.FolderNotWritable, refused.Problem);

        var view = stage.Open(new StageFrame());
        await TabStage.UntilAsync(() => view.Problem is not null, "the tab's word about it");
        Assert.Equal(TabProblem.FolderNotWritable, view.Problem);

        File.Delete(stage.Folder);
        Assert.Equal(stage.Folder, (await stage.Browser.GetAsync()).UserDataFolder);
    });

    /// <summary>A dump of a crash holds memory of the program.</summary>
    [Fact(Explicit = true)]
    public Task Crash_dumps_are_deleted_at_the_start() => TabStage.RunAsync(async stage =>
    {
        string[] dumps = [.. new[] { stage.Folder, stage.Folder + "-2" }.Select(folder => Path.Combine(folder, "EBWebView", "Crashpad", "reports", "a.dmp"))];
        foreach (var dump in dumps)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dump)!);
            await File.WriteAllTextAsync(dump, "a");
        }

        await stage.Browser.GetAsync();

        Assert.All(dumps, dump => Assert.False(File.Exists(dump)));
    });

    [Fact(Explicit = true)]
    public Task Work_that_nobody_waited_for_is_written_down_without_its_text() => TabStage.RunAsync(async stage =>
    {
        Lose();
        await TabStage.UntilAsync(() =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            return stage.Log.Any(line => line.Contains(nameof(Lose), StringComparison.Ordinal));
        }, "the lost work");

        Assert.DoesNotContain(stage.Log, line => line.Contains("müşterinin", StringComparison.Ordinal));
    });

    /// <summary>Of its own, so no variable of the test keeps the task alive.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Lose()
    {
        static async Task FailAsync()
        {
            await Task.Yield();
            throw new InvalidOperationException("müşterinin adı");
        }

        _ = FailAsync();
    }
}
