using System.Text;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Otomasyon.Desktop.Pages;
using Otomasyon.Desktop.Tabs;

namespace Otomasyon.Desktop.Tests.Tabs;

/// <summary>A page in its web view: opened behind, kept private, its right mouse button, and a window in the middle of its code.</summary>
[Collection(TabStage.Collection)]
public sealed class TabViewTests
{
    [Fact(Explicit = true)]
    public Task A_tab_opened_behind_loads_hidden_and_keeps_its_page_when_shown() => TabStage.RunAsync(async stage =>
    {
        var frame = new StageFrame("/gorevler");
        var view = stage.Open(frame, Visibility.Collapsed);
        var titles = new List<string>();
        view.TitleChanged += titles.Add;
        await stage.DrawnAsync(view, frame);
        await TabStage.UntilAsync(() => titles.LastOrDefault() == "Görevler", "the title");

        Assert.Equal("\"hidden\"", await TabStage.JsAsync(view, "document.visibilityState"));
        // Drawn in the size it will be shown in.
        Assert.Equal("[900,600]", await TabStage.JsAsync(view, "[innerWidth, innerHeight]"));
        Assert.Equal(CoreWebView2MemoryUsageTargetLevel.Low, TabStage.Web(view).MemoryUsageTargetLevel);

        view.Visibility = Visibility.Visible;
        await TabStage.UntilAsync(async () => await TabStage.JsAsync(view, "document.visibilityState") == "\"visible\"", "the page on the screen");
        Assert.Equal("[900,600]", await TabStage.JsAsync(view, "[innerWidth, innerHeight]"));
        Assert.Equal(CoreWebView2MemoryUsageTargetLevel.Normal, TabStage.Web(view).MemoryUsageTargetLevel);

        view.Visibility = Visibility.Collapsed;
        Assert.Equal(CoreWebView2MemoryUsageTargetLevel.Low, TabStage.Web(view).MemoryUsageTargetLevel);
        Assert.Single(frame.Loads);
        Assert.Null(view.Problem);
    });

    /// <summary>The window of a hidden page is there all the time. A screen reader would come to an empty text without a name for each tab.</summary>
    [Fact(Explicit = true)]
    public Task A_screen_reader_comes_only_to_the_page_that_is_seen() => TabStage.RunAsync(async stage =>
    {
        var (front, behind) = (new StageFrame("/gorevler"), new StageFrame("/bildirimler"));
        var first = await stage.OpenDrawnAsync(front);
        var second = await stage.OpenDrawnAsync(behind, Visibility.Collapsed);

        var one = await stage.SpokenAsync();
        (first.Visibility, second.Visibility) = (Visibility.Collapsed, Visibility.Visible);
        var other = await stage.SpokenAsync();

        TestContext.Current.TestOutputHelper?.WriteLine(string.Join(Environment.NewLine, [.. one, "--", .. other]));
        Assert.Equal((1, 1), (one.Count, other.Count));
    });

    /// <summary>The tab before it goes away then: said too early, the bare ground is seen. The browser notes itself when the first picture is on the screen.</summary>
    [Fact(Explicit = true)]
    public Task Shown_for_the_first_time_it_says_that_it_is_drawn_only_when_its_picture_is_there() => TabStage.RunAsync(async stage =>
    {
        var early = 0;
        for (var turn = 0; turn < 12; turn++)
        {
            var view = await stage.OpenDrawnAsync(new StageFrame("/gorevler"), Visibility.Collapsed);
            view.Visibility = Visibility.Visible;
            await view.SeenAsync().WaitAsync(TimeSpan.FromSeconds(5));
            early += await TabStage.JsAsync(view, "performance.getEntriesByName('first-contentful-paint').length") == "0" ? 1 : 0;
            await stage.CloseAsync(view);
        }

        Assert.Equal(0, early);
    });

    /// <summary>The program itself may bring a tab to the front at any moment, when the one before it was closed.</summary>
    [Theory(Explicit = true)]
    [InlineData(Visibility.Visible)]
    [InlineData(Visibility.Collapsed)]
    public Task A_tab_shown_or_hidden_while_it_starts_knows_which(Visibility last) => TabStage.RunAsync(async stage =>
    {
        await stage.OpenDrawnAsync(new StageFrame());
        var seen = new List<string>();
        for (var turn = 0; turn < 5; turn++)
        {
            var frame = new StageFrame("/gorevler");
            var view = stage.Open(frame, last == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible);
            // The moment the browser's part of it is there, and the control has not come to listening yet.
            while (((WebView2)view.Child!).CoreWebView2 is null)
            {
                await Dispatcher.Yield(DispatcherPriority.Normal);
            }

            view.Visibility = last;
            await stage.DrawnAsync(view, frame);
            seen.Add(await TabStage.JsAsync(view, "document.visibilityState"));
            await stage.CloseAsync(view);
        }

        Assert.Equal(Enumerable.Repeat(last == Visibility.Visible ? "\"visible\"" : "\"hidden\"", 5), seen);
    });

    [Fact(Explicit = true)]
    public Task A_page_that_never_comes_is_given_up_and_can_be_opened_anew() => TabStage.RunAsync(async stage =>
    {
        var frame = new StageFrame();
        var view = await stage.OpenLostAsync(frame, TimeSpan.FromSeconds(1));
        Assert.True(view.IsStarting);
        await TabStage.UntilAsync(() => !view.IsStarting, "the end of the wait");

        Assert.Equal(TabProblem.NotStartedInTime, view.Problem);
        await view.ReloadAsync();
        await stage.DrawnAsync(view, frame);
        // Not given up a second time.
        await Task.Delay(1500);
        Assert.Null(view.Problem);
    });

    /// <summary>The browser fetches pages in a process of its own, and when that ends it does not say what was lost.</summary>
    [Fact(Explicit = true)]
    public Task A_page_lost_with_the_process_that_fetches_it_is_asked_for_again() => TabStage.RunAsync(async stage =>
    {
        var frame = new StageFrame();
        var view = await stage.OpenLostAsync(frame, TimeSpan.FromMinutes(1));

        foreach (var process in TabStage.Web(view).Environment.GetProcessInfos().Where(process => process.Kind == CoreWebView2ProcessKind.Utility))
        {
            TabStage.Kill(process.ProcessId);
        }

        await stage.DrawnAsync(view, frame);
        Assert.Null(view.Problem);
    });

    /// <summary>F5 would throw away what was typed, and Ctrl+P would print past our settings. What is typed for one customer may not be offered for the next.</summary>
    [Fact(Explicit = true)]
    public Task It_has_nothing_of_a_browser() => TabStage.RunAsync(async stage =>
    {
        var view = await stage.OpenDrawnAsync(new StageFrame());
        var settings = TabStage.Web(view).Settings;

        Assert.False(settings.AreBrowserAcceleratorKeysEnabled);
        Assert.False(settings.AreDevToolsEnabled);
        Assert.False(settings.IsZoomControlEnabled);
        Assert.False(settings.IsPinchZoomEnabled);
        Assert.False(settings.IsSwipeNavigationEnabled);
        Assert.False(settings.IsStatusBarEnabled);
        Assert.False(settings.IsGeneralAutofillEnabled);
        Assert.False(settings.IsPasswordAutosaveEnabled);
        Assert.False(settings.IsReputationCheckingRequired);
        Assert.False(settings.AreDefaultScriptDialogsEnabled);
    });

    /// <summary>Only the address of a screen gets the host page. Given for a script, the page would fail in a place that says nothing.</summary>
    [Fact(Explicit = true)]
    public Task A_file_that_is_not_there_is_missed() => TabStage.RunAsync(async stage =>
    {
        var view = await stage.OpenDrawnAsync(new StageFrame());

        await TabStage.JsAsync(view, "fetch('/js/yok.js').then(answer => window.cevap = answer.status); void 0");
        await TabStage.UntilAsync(async () => await TabStage.JsAsync(view, "window.cevap") != "null", "the answer");

        Assert.Equal("404", await TabStage.JsAsync(view, "window.cevap"));
    });

    /// <summary>What was typed and seen is in no file, neither while the program runs nor afterwards.</summary>
    [Fact(Explicit = true)]
    public Task Nothing_of_a_page_is_written_to_the_disk() => TabStage.RunAsync(async stage =>
    {
        // In two halves, so this very test does not stand in the folder as a whole.
        var mark = "iz-" + Guid.NewGuid().ToString("N");
        var frame = new StageFrame();
        var view = await stage.OpenDrawnAsync(frame);
        await TabStage.JsAsync(view, $$"""
            localStorage.setItem('a', '{{mark}}');
            sessionStorage.setItem('a', '{{mark}}');
            document.cookie = 'a={{mark}}; max-age=86400; secure';
            history.pushState(null, '', '/bildirimler?{{mark}}');
            document.title = '{{mark}}';
            """);
        Assert.Equal($"\"{mark}\"", await TabStage.JsAsync(view, "localStorage.getItem('a')"));
        await Task.Delay(1000);

        var browser = TabStage.BrowserOf(view);
        await stage.CloseAsync(view);
        await TabStage.EndedAsync(browser);

        var files = Directory.EnumerateFiles(stage.Folder, "*", SearchOption.AllDirectories).ToList();
        Assert.NotEmpty(files);
        Assert.DoesNotContain(files, file => file.Contains(mark, StringComparison.Ordinal) || Holds(File.ReadAllBytes(file), mark));
    });

    [Fact(Explicit = true)]
    public Task The_right_button_offers_to_edit_and_nothing_else() => TabStage.RunAsync(async stage =>
    {
        var view = await stage.OpenDrawnAsync(new StageFrame());
        await TabStage.JsAsync(view, """
            document.body.insertAdjacentHTML('beforeend', `<div style="position:fixed;inset:0;z-index:99999;background:white">
                <input id="kutu" value="6204 2RS"><p id="yazi">rulman</p><a id="link" href="/gorevler">Görevler</a></div>`);
            """);
        IReadOnlyList<string>? offered = null;
        string? chosen = null;
        // Hears of the menu after the tab has cut it down, chooses in place of a person, and keeps it from really opening.
        TabStage.Web(view).ContextMenuRequested += (_, menu) =>
        {
            offered = menu.Handled ? [] : [.. menu.MenuItems.Select(item => item.Name)];
            menu.SelectedCommandId = menu.MenuItems.FirstOrDefault(item => item.Name == chosen)?.CommandId ?? -1;
            menu.Handled = true;
        };

        async Task<IReadOnlyList<string>> OfferedAt(string selector)
        {
            offered = null;
            await TabStage.PressAsync(view, selector, "right");
            await TabStage.UntilAsync(() => offered is not null, "the right button on " + selector);
            return offered!;
        }

        Assert.Equal(["undo", "redo", "cut", "copy", "paste", "selectAll"], await OfferedAt("#kutu"));
        // What is left of the menu works. Not tried here: the clipboard, which is the person's at this computer.
        chosen = "selectAll";
        await OfferedAt("#kutu");
        await TabStage.UntilAsync(async () => await TabStage.JsAsync(view, "getSelection().toString()") == "\"6204 2RS\"", "the whole text selected");
        chosen = null;
        await TabStage.JsAsync(view, "getSelection().removeAllRanges()");
        Assert.Empty(await OfferedAt("#link"));
        Assert.Empty(await OfferedAt("#yazi"));
        await TabStage.JsAsync(view, "getSelection().selectAllChildren(document.querySelector('#yazi'))");
        Assert.Equal(["copy"], await OfferedAt("#yazi"));
    });

    /// <summary>
    /// The code of a page opens windows that wait for an answer: to save, to print, to ask. It runs on a message of the web view, and inside the event
    /// that brings the message WebView2 bears no such window: the page behind it would stand still.
    /// </summary>
    [Fact(Explicit = true)]
    public Task The_code_of_a_page_may_open_a_window_that_waits() => TabStage.RunAsync(async stage =>
    {
        TabView? view = null;
        string? behind = null;
        var frame = new StageFrame
        {
            OnFollow = _ =>
            {
                var question = new Window { Title = "Otomasyon denemesi: soru", Left = 60, Top = 60, Width = 260, Height = 120, ShowActivated = false };
                question.Loaded += async (_, _) =>
                {
                    // While it waits the page behind it goes on, and so does its talk with us.
                    var answer = TabStage.JsAsync(view!, "1 + 1");
                    behind = await Task.WhenAny(answer, Task.Delay(TimeSpan.FromSeconds(5))) == answer ? await answer : "stands still";
                    question.Close();
                };
                question.ShowDialog();
                return true;
            },
        };
        view = await stage.OpenDrawnAsync(frame);

        await TabStage.JsAsync(view, "Blazor.navigateTo('/gorevler')");
        await TabStage.UntilAsync(() => frame.Heard.Contains("went /gorevler"), "the move after the window");

        Assert.Equal("2", behind);
        Assert.Null(view.Problem);
    });

    /// <summary>A screen that throws: the tab hears of it, the page says it in our words, and its button opens it anew.</summary>
    [Fact(Explicit = true)]
    public Task A_page_that_failed_can_be_opened_anew() => TabStage.RunAsync(async stage =>
    {
        var works = stage.Server;
        stage.Server = () => throw new InvalidOperationException("müşterinin adı");
        var frame = new StageFrame("/bildirimler?a=1");
        var view = stage.Open(frame);
        var problems = new List<TabProblem?>();
        view.ProblemChanged += () => problems.Add(view.Problem);
        await TabStage.UntilAsync(() => view.Problem is not null, "the failure");

        Assert.Equal([TabProblem.PageFailed], problems);
        Assert.Equal($"\"{PageTexts.Failed} {PageTexts.TypedIsLost} {PageTexts.OpenAnew}\"", await TabStage.JsAsync(view, "document.querySelector('#app').innerText.trim().replace(/\\s+/g, ' ')"));
        Assert.Contains(typeof(InvalidOperationException).FullName!, Assert.Single(stage.Log), StringComparison.Ordinal);
        Assert.DoesNotContain("müşterinin", Assert.Single(stage.Log), StringComparison.Ordinal);

        stage.Server = works;
        await TabStage.PressAsync(view, "#app button");
        await stage.DrawnAsync(view, frame, load: 2);

        Assert.Equal([TabProblem.PageFailed, null], problems);
        Assert.Equal("/bildirimler?a=1", frame.Address);
        Assert.True(frame.Loads[0].Disposed);
    });

    private static bool Holds(byte[] file, string mark) =>
        file.AsSpan().IndexOf(Encoding.UTF8.GetBytes(mark)) >= 0 || file.AsSpan().IndexOf(Encoding.Unicode.GetBytes(mark)) >= 0;
}
