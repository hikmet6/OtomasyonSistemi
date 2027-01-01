using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Otomasyon.Desktop.Tabs;

namespace Otomasyon.Desktop.Tests.Tabs;

/// <summary>A tab closes in whatever state its page is, and nothing of it stays behind (the trial found four states in which it waited for ever).</summary>
[Collection(TabStage.Collection)]
public sealed class TabViewClosingTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(3);

    [Theory(Explicit = true)]
    [InlineData(0)]
    [InlineData(150)]
    [InlineData(500)]
    public Task While_it_starts(int after) => TabStage.RunAsync(async stage =>
    {
        // Another tab, so the browser itself is running and a closed one shows whether its process goes.
        await stage.OpenDrawnAsync(new StageFrame());
        var frame = new StageFrame();
        var view = stage.Open(frame);
        await Task.Delay(after);

        await CloseInTimeAsync(stage, view);

        // Nothing comes up after all.
        await Task.Delay(500);
        Assert.Null(view.Child);
        Assert.Null(view.Problem);
        Assert.All(frame.Loads, load => Assert.True(load.Disposed));
        Assert.Empty(stage.Log);
    });

    /// <summary>
    /// The control never ends some of the starts in which it is disposed. A tab that went on waiting for it would after a minute take the browser behind
    /// all the others for one that does not start.
    /// </summary>
    [Fact(Explicit = true)]
    public Task At_any_moment_of_its_start_and_waits_for_nothing() => TabStage.RunAsync(async stage =>
    {
        await stage.OpenDrawnAsync(new StageFrame());
        var closed = new List<WeakReference>();
        for (var after = 0; after <= 150; after += 10)
        {
            closed.Add(await OpenAndCloseAsync(stage, after));
        }

        await TabStage.UntilAsync(() =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            return closed.All(view => !view.IsAlive);
        }, "every closed tab to be let go");
        // What a start that nobody waits for any more still throws would turn up by now.
        Assert.Empty(stage.Log);
    });

    [Fact(Explicit = true)]
    public Task While_its_screen_waits_for_the_server() => TabStage.RunAsync(async stage =>
    {
        var answer = new TaskCompletionSource<HttpResponseMessage>();
        var asked = false;
        stage.Server = () =>
        {
            asked = true;
            return answer.Task;
        };
        var view = await stage.OpenDrawnAsync(new StageFrame());
        await TabStage.UntilAsync(() => asked, "the question to the server");

        await CloseInTimeAsync(stage, view);

        // The screen goes on and finds its services gone. Nobody sees it any more, and it is no fault.
        answer.SetException(new ObjectDisposedException("a service of the page"));
        await Task.Delay(300);
        Assert.Empty(stage.Log);
    });

    [Fact(Explicit = true)]
    public Task Healthy() => TabStage.RunAsync(async stage =>
    {
        var frame = new StageFrame("/");
        var view = await stage.OpenDrawnAsync(frame);
        await stage.OpenDrawnAsync(new StageFrame());
        var renderer = await RendererAsync(view, "/");

        await CloseInTimeAsync(stage, view);

        Assert.True(Assert.Single(frame.Loads).Disposed);
        await TabStage.EndedAsync(renderer);
        Assert.Empty(stage.Log);
    });

    [Fact(Explicit = true)]
    public Task Thrown_out_of_its_boundary() => TabStage.RunAsync(async stage =>
    {
        var frame = new StageFrame { OnFollow = _ => throw new InvalidOperationException("müşterinin adı") };
        var view = await stage.OpenDrawnAsync(frame);
        await TabStage.JsAsync(view, "Blazor.navigateTo('/gorevler')");
        await TabStage.UntilAsync(() => view.Problem is not null, "the failure");

        // The tab is told, the page shows it, and the log has the place but not the exception's text, which may quote what somebody typed.
        Assert.Equal(TabProblem.PageFailed, view.Problem);
        await TabStage.UntilAsync(async () => await TabStage.JsAsync(view, "getComputedStyle(document.querySelector('#blazor-error-ui')).display") == "\"block\"", "the page's own words");
        Assert.Contains(stage.Log, line => line.Contains(nameof(Thrown_out_of_its_boundary), StringComparison.Ordinal));
        Assert.DoesNotContain(stage.Log, line => line.Contains("müşterinin", StringComparison.Ordinal));

        await CloseInTimeAsync(stage, view);
        Assert.True(Assert.Single(frame.Loads).Disposed);
    });

    /// <summary>It is not waited for for ever, and its web view is gone all the same.</summary>
    [Fact(Explicit = true)]
    public Task With_a_service_that_never_ends() => TabStage.RunAsync(async stage =>
    {
        var frame = new StageFrame();
        var view = await stage.OpenDrawnAsync(frame);
        await stage.OpenDrawnAsync(new StageFrame("/gorevler"));
        var renderer = await RendererAsync(view, "/bildirimler");
        frame.Loads[0].Ending = new TaskCompletionSource().Task;

        await stage.CloseAsync(view).WaitAsync(TimeSpan.FromSeconds(10));

        await TabStage.EndedAsync(renderer);
        Assert.Contains(stage.Log, line => line.Contains("did not end within", StringComparison.Ordinal));
    });

    [Fact(Explicit = true)]
    public Task In_an_endless_loop() => TabStage.RunAsync(async stage =>
    {
        var frame = new StageFrame();
        var view = await stage.OpenDrawnAsync(frame);
        _ = TabStage.JsAsync(view, "while (true) { }");
        await Task.Delay(200);
        // Blazor now waits for an answer of a page that gives none.
        frame.Page!.GoTo("/gorevler");

        await CloseInTimeAsync(stage, view);
        Assert.True(Assert.Single(frame.Loads).Disposed);
        Assert.Empty(stage.Log);
    });

    [Fact(Explicit = true)]
    public Task With_its_process_gone() => TabStage.RunAsync(async stage =>
    {
        var frame = new StageFrame();
        var view = await stage.OpenDrawnAsync(frame);
        var other = await stage.OpenDrawnAsync(new StageFrame("/gorevler"));
        TabStage.Kill(await RendererAsync(view, "/bildirimler"));
        await TabStage.UntilAsync(() => view.Problem is not null, "the end of the page's process");

        Assert.Equal(TabProblem.ProcessEnded, view.Problem);
        Assert.Null(other.Problem);
        Assert.Equal("2", await TabStage.JsAsync(other, "1 + 1"));

        await CloseInTimeAsync(stage, view);
        Assert.True(Assert.Single(frame.Loads).Disposed);
    });

    [Fact(Explicit = true)]
    public Task With_the_browser_gone() => TabStage.RunAsync(async stage =>
    {
        StageFrame[] frames = [new(), new("/gorevler")];
        var views = new[] { await stage.OpenDrawnAsync(frames[0]), await stage.OpenDrawnAsync(frames[1]) };
        TabStage.Kill(TabStage.BrowserOf(views[0]));
        await TabStage.UntilAsync(() => views.All(view => view.Problem is not null), "the end of the browser");

        Assert.All(views, view => Assert.Equal(TabProblem.ProcessEnded, view.Problem));

        // The person goes from tab to tab before anything is done about it.
        views[0].Visibility = Visibility.Collapsed;
        views[0].Visibility = Visibility.Visible;
        // The keyboard comes to it. Only the control is told so: the real one stays with whoever is working at this computer.
        views[0].Child!.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, views[0].Child) { RoutedEvent = Keyboard.GotKeyboardFocusEvent });

        // One is closed, the other comes back at its address in a new browser.
        await CloseInTimeAsync(stage, views[0]);
        await views[1].ReloadAsync();
        await stage.DrawnAsync(views[1], frames[1], load: 2);
        Assert.Null(views[1].Problem);
        Assert.Equal("\"/gorevler\"", await TabStage.JsAsync(views[1], "location.pathname"));
        Assert.All(frames.Select(frame => frame.Loads[0]), load => Assert.True(load.Disposed));
    });

    /// <summary>Of its own, so no variable of the test holds the tab.</summary>
    private static async Task<WeakReference> OpenAndCloseAsync(TabStage stage, int after)
    {
        var view = stage.Open(new StageFrame());
        await Task.Delay(after);
        await stage.CloseAsync(view);
        return new WeakReference(view);
    }

    private static async Task CloseInTimeAsync(TabStage stage, TabView view)
    {
        var clock = Stopwatch.StartNew();
        await stage.CloseAsync(view);
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, Limit);
    }

    private static async Task<int> RendererAsync(TabView view, string path)
    {
        var processes = await TabStage.Web(view).Environment.GetProcessExtendedInfosAsync();
        return processes.Single(process => process.ProcessInfo.Kind == CoreWebView2ProcessKind.Renderer
            && process.AssociatedFrameInfos.Any(frame => frame.Source == PageLink.App.GetLeftPart(UriPartial.Authority) + path)).ProcessInfo.ProcessId;
    }
}
