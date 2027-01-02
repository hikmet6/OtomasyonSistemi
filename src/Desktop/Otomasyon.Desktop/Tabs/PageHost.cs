using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebView;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Desktop.Pages;

namespace Otomasyon.Desktop.Tabs;

/// <summary>What a page tells the tab it is drawn in.</summary>
internal interface IPageOwner
{
    /// <summary>The place the page has when it is shown.</summary>
    Size Room { get; }

    void Titled(string title);

    void Opens(TabLink link);

    /// <summary>The page is to be loaded anew at the address the tab has now.</summary>
    void StartsAnew();

    /// <summary>What is wrong with the page; null: it is drawn and answers.</summary>
    void Stands(TabProblem? problem);
}

/// <summary>
/// One page in a web view of its own, from its start to its end: Blazor's <see cref="WebViewManager"/> over the WebView2 control that is a real window.
/// It lives once; a page that is loaded anew gets a new one (<see cref="TabView"/>).
/// </summary>
internal sealed class PageHost(WebEnvironment environment, IServiceProvider services, ITabFrame frame, IPageOwner owner, ILogger log)
    : WebViewManager(services, new UiDispatcher(System.Windows.Threading.Dispatcher.CurrentDispatcher), PageLink.App, new PageFiles(), new JSComponentConfigurationStore(), "index.html")
{
    /// <summary>
    /// Three turns of the page's own drawing. The browser begins with a picture while the one before is still on its way to the screen: only the third says
    /// that the first has arrived. After two, one change of 27 still showed a page half drawn; after three, none.
    /// The very first picture of a page that was opened behind takes longer than that: in 27 of 40 first showings it came up to 26 ms after the third turn, and in 4
    /// the bare ground was seen. The browser says itself when it is on the screen ("first-contentful-paint"), so there the page waits for that.
    /// </summary>
    private static readonly string ThreePictures = JsonSerializer.Serialize(new
    {
        expression = """
            new Promise(done => requestAnimationFrame(() => requestAnimationFrame(() => requestAnimationFrame(() => {
                if (performance.getEntriesByName('first-contentful-paint').length) return done();
                new PerformanceObserver((_, watch) => { watch.disconnect(); requestAnimationFrame(done); }).observe({ type: 'paint', buffered: true });
            }))))
            """,
        awaitPromise = true,
    });

    private static readonly TimeSpan CloseLimit = TimeSpan.FromSeconds(3);

    private readonly IOutsidePrograms outside = services.GetRequiredService<IOutsidePrograms>();

    /// <summary>The JS calls the page has not answered yet.</summary>
    private readonly HashSet<long> unanswered = [];

    private readonly CancellationTokenSource closing = new();

    /// <summary>The page is drawn for the first time, or it is known what keeps it from that.</summary>
    private readonly TaskCompletionSource arrived = new();

    private Task<CoreWebView2Environment>? browser;
    private TabProblem? problem;
    private bool loaded;
    private bool shown;
    private bool settling;
    private Task? ending;

    public PageControl View { get; } = new();

    private bool Closed => closing.IsCancellationRequested;

    /// <summary>Starts the browser where it is not running yet, and goes to the tab's address. A start that fails ends the host and says why.</summary>
    public async Task StartAsync()
    {
        browser = environment.GetAsync();
        try
        {
            // Closing ends this wait. The control does not always end a start in which it is disposed: the limit would run out, and a browser that is well
            // would be taken for one that does not start.
            await OpenAsync(browser).WaitAsync(WebEnvironment.StartLimit, closing.Token);
        }
        catch (OperationCanceledException) when (Closed)
        {
        }
        catch (TimeoutException)
        {
            environment.NotInTime(browser);
            await GiveUpAsync(TabProblem.NotStartedInTime);
        }
        catch (WebStartException exception)
        {
            log.LogError(exception, "A tab cannot start.");
            await GiveUpAsync(exception.Problem);
        }
        catch (Exception exception)
        {
            log.LogError(exception, "A tab cannot start.");
            // It may be the browser's environment that is broken. The next start makes one of its own.
            environment.Ended(browser);
            await GiveUpAsync(TabProblem.NotStarted);
        }
    }

    /// <summary>
    /// The control is shown or hidden. While it starts it reads that once and follows it only a step later: what came between would be lost, and a page that is
    /// seen would stand there empty. So it waits for the end of the start.
    /// </summary>
    public void Show(bool visible)
    {
        shown = visible;
        if (!settling)
        {
            View.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>
    /// Ends the page in whatever state it is. Blazor and the components call JS while they are disposed and wait for the answer, which a page that
    /// broke, hangs or lost its process never gives: closing would take for ever. So from here on the host answers in its place, and what a component
    /// wants to do in the page while it is disposed does not reach it. The control must be out of the window before this.
    /// </summary>
    public Task CloseAsync()
    {
        closing.Cancel();
        return ending ??= EndAsync();
    }

    /// <summary>See <see cref="TabView.SeenAsync"/>. A page that is hidden has no turn to draw, so this waits until it is shown.</summary>
    public async Task SeenAsync()
    {
        try
        {
            if (View.CoreWebView2 is { } web)
            {
                await web.CallDevToolsProtocolMethodAsync("Runtime.evaluate", ThreePictures);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or COMException)
        {
            // It ended: there is nothing to wait for.
        }
    }

    protected override void NavigateCore(Uri absoluteUri) => View.CoreWebView2.Navigate(absoluteUri.AbsoluteUri);

    protected override void SendMessage(string message)
    {
        var call = BlazorMessage.CallIn(message);
        if (Closed)
        {
            if (call is { } late)
            {
                AnswerInPlaceOfPage(late);
            }

            return;
        }

        if (call is { } number)
        {
            unanswered.Add(number);
        }

        if (BlazorMessage.UnhandledIn(message) is { } stack)
        {
            PageFaults.WriteUnhandled(log, stack);
            Later(() => Stand(TabProblem.PageFailed));
        }

        InBrowser(web => web.PostWebMessageAsString(message));
    }

    private async Task OpenAsync(Task<CoreWebView2Environment> starting)
    {
        var made = await starting;
        if (Closed)
        {
            return;
        }

        var options = made.CreateCoreWebView2ControllerOptions();
        // Nothing of a page is written to the disk, and nothing of it is left when the program ends.
        options.IsInPrivateModeEnabled = true;
        settling = true;
        try
        {
            await View.EnsureCoreWebView2Async(made, options);
        }
        catch (Exception) when (Closed)
        {
            // The control was disposed while it started, and gives up its start with one exception or another.
        }

        settling = false;
        if (Closed)
        {
            return;
        }

        Show(shown);
        if (!View.IsVisible)
        {
            View.SizeHidden(owner.Room);
        }

        var web = View.CoreWebView2;
        Set(web.Settings);
        Listen(web, made);
        FollowVisibility();
        await web.AddScriptToExecuteOnDocumentCreatedAsync(PageScript.Text);
        if (Closed)
        {
            return;
        }

        await AddRootComponentAsync(typeof(TabRoot), "#app", ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(TabRoot.Frame)] = frame,
            [nameof(TabRoot.Failed)] = (Action<Exception>)Failed,
            [nameof(TabRoot.Drawn)] = (Action)(() => Stand(null)),
        }));
        // The title of a screen reaches the tab only through this second root.
        await AddRootComponentAsync(typeof(HeadOutlet), "head::after", ParameterView.Empty);
        // Put together as text: resolved against the app's own, an address that begins with "//" or "C:" would leave it.
        Navigate(PageLink.App.GetLeftPart(UriPartial.Authority) + frame.Address);
        _ = WaitForPageAsync();
    }

    /// <summary>Nothing says that a page does not come: without this the tab would stand there for ever, on its way.</summary>
    private async Task WaitForPageAsync()
    {
        try
        {
            await arrived.Task.WaitAsync(environment.PageLimit, closing.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (TimeoutException)
        {
            log.LogError("A page was not there within {Limit}.", environment.PageLimit);
            await GiveUpAsync(TabProblem.NotStartedInTime);
        }
    }

    /// <summary>A start that comes after all must not bring up a page in a tab that says it has none.</summary>
    private async Task GiveUpAsync(TabProblem reason)
    {
        await CloseAsync();
        owner.Stands(reason);
    }

    private async Task EndAsync()
    {
        foreach (var call in unanswered)
        {
            AnswerInPlaceOfPage(call);
        }

        try
        {
            await DisposeAsync().AsTask().WaitAsync(CloseLimit);
        }
        catch (TimeoutException)
        {
            log.LogError("A page did not end within {Limit}; its tab was closed without it.", CloseLimit);
        }
        catch (Exception exception)
        {
            // A service of the page threw while it was disposed.
            PageFaults.Write(log, exception);
        }
        finally
        {
            View.Dispose();
        }
    }

    /// <summary>For what may happen when the browser has ended: then there is nothing to do, and the event that says so has come or is on the way.</summary>
    private void InBrowser(Action<CoreWebView2> work)
    {
        try
        {
            work(View.CoreWebView2);
        }
        catch (Exception exception) when (exception is InvalidOperationException or COMException)
        {
        }
    }

    private void AnswerInPlaceOfPage(long call) =>
        View.Dispatcher.BeginInvoke(() => MessageReceived(PageLink.App, BlazorMessage.EmptyAnswer(call)));

    private static void Set(CoreWebView2Settings settings)
    {
        // Ctrl+P, F5 and the like belong to a browser: they would print past our settings and throw away what was typed.
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.AreDevToolsEnabled = false;
        settings.IsZoomControlEnabled = false;
        settings.IsPinchZoomEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.IsStatusBarEnabled = false;
        // Names and addresses typed for one customer would be offered for the next.
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        // SmartScreen asks Microsoft about addresses, and the view opens none but ours.
        settings.IsReputationCheckingRequired = false;
        // Its own question whether to leave a page with unsaved changes: the frame asks that, and no page is ever left here (see Move).
        settings.AreDefaultScriptDialogsEnabled = false;
    }

    private void Listen(CoreWebView2 web, CoreWebView2Environment made)
    {
        web.AddWebResourceRequestedFilter(PageLink.App + "*", CoreWebView2WebResourceContext.All);
        web.WebResourceRequested += (_, request) => Answer(request, made);
        web.WebMessageReceived += (_, message) => Hear(message);
        web.NavigationStarting += (_, move) => Move(move);
        web.NewWindowRequested += (_, window) =>
        {
            window.Handled = true;
            Go(PageLink.Of(window.Uri), behind: false, window.IsUserInitiated);
        };
        web.ContextMenuRequested += (_, menu) => PageMenu.CutDown(menu);
        web.ScriptDialogOpening += (_, dialog) =>
        {
            if (dialog.Kind == CoreWebView2ScriptDialogKind.Beforeunload)
            {
                dialog.Accept();
            }
        };
        web.DocumentTitleChanged += (_, _) =>
        {
            var title = web.DocumentTitle;
            Later(() => owner.Titled(title));
        };
        // The browser goes to a few addresses of its own (about:srcdoc) although Move says no, and shows a page of its own there.
        web.SourceChanged += (_, _) =>
        {
            if (loaded && PageLink.Of(web.Source).Target != LinkTarget.App)
            {
                log.LogError("A page left the program for an address of the browser.");
                Later(() => Stand(TabProblem.ProcessEnded));
            }
        };
        web.ProcessFailed += (_, failed) => ProcessFailed(failed);
    }

    /// <summary>A hidden page goes on running, but its memory may be given to others. Hidden is also a tab in a part of the window that is not shown.</summary>
    private void FollowVisibility()
    {
        void Follow() => InBrowser(web =>
            web.MemoryUsageTargetLevel = View.IsVisible ? CoreWebView2MemoryUsageTargetLevel.Normal : CoreWebView2MemoryUsageTargetLevel.Low);

        Follow();
        View.IsVisibleChanged += (_, _) =>
        {
            if (!Closed)
            {
                Follow();
            }
        };
    }

    /// <summary>
    /// Runs when the event of the web view is over, in the order the events came. WebView2 does not bear a window that waits for an answer inside one of
    /// its events (Microsoft, "Threading model for WebView2 apps"): it would hang there. The code of a page opens such windows, and so does the frame's.
    /// </summary>
    private void Later(Action work) => View.Dispatcher.BeginInvoke(() =>
    {
        if (!Closed)
        {
            work();
        }
    });

    private void Answer(CoreWebView2WebResourceRequestedEventArgs request, CoreWebView2Environment made)
    {
        // The address of a screen has no file: it gets the host page, in which the router draws the screen. A picture or a script without one gets a 404.
        var isPage = request.ResourceContext == CoreWebView2WebResourceContext.Document;
        if (TryGetResponseContent(request.Request.Uri.Split('?')[0], isPage, out var code, out var message, out var content, out var headers))
        {
            request.Response = made.CreateWebResourceResponse(content, code, message, string.Join("\r\n", headers.Select(header => $"{header.Key}: {header.Value}")));
        }
    }

    private void Hear(CoreWebView2WebMessageReceivedEventArgs message)
    {
        string text;
        try
        {
            text = message.TryGetWebMessageAsString();
        }
        catch (ArgumentException)
        {
            // Not a text, so neither Blazor's nor ours.
            return;
        }

        var source = new Uri(message.Source);
        Later(() => Hear(source, text));
    }

    private void Hear(Uri source, string text)
    {
        if (problem == TabProblem.NotResponding)
        {
            Stand(null);
        }

        if (PageScript.BehindIn(text) is { } address)
        {
            Go(PageLink.Of(address), behind: true, pressed: true);
            return;
        }

        if (BlazorMessage.AnsweredIn(text) is { } call)
        {
            unanswered.Remove(call);
        }

        MessageReceived(source, text);
    }

    private void Move(CoreWebView2NavigationStartingEventArgs move)
    {
        var link = PageLink.Of(move.Uri);
        if (link.Target == LinkTarget.App && !loaded)
        {
            loaded = true;
            return;
        }

        move.Cancel = true;
        if (link.Target == LinkTarget.App)
        {
            // The page would be loaded again in this web view: its own button after a failure, or the router, which does this for a link it does not know.
            // The tab has one way for that, which holds in every state, and takes it.
            Later(() =>
            {
                frame.Went(link.Address);
                owner.StartsAnew();
            });
        }
        else
        {
            Go(link, behind: false, move.IsUserInitiated);
        }
    }

    /// <param name="pressed">A person asked for it. Without that no page starts another program.</param>
    private void Go(PageLink link, bool behind, bool pressed) => Later(() =>
    {
        switch (link.Target)
        {
            case LinkTarget.App:
                owner.Opens(new TabLink(link.Address, behind));
                break;
            case LinkTarget.Outside when pressed:
                outside.Open(link.Address);
                break;
        }
    });

    private void ProcessFailed(CoreWebView2ProcessFailedEventArgs failed)
    {
        log.LogError("A process of the browser failed: {Kind}, {Reason}, exit code {Code}.", failed.ProcessFailedKind, failed.Reason, failed.ExitCode);
        switch (failed.ProcessFailedKind)
        {
            case CoreWebView2ProcessFailedKind.BrowserProcessExited:
                environment.Ended(browser!);
                Later(() => Stand(TabProblem.ProcessEnded));
                break;
            case CoreWebView2ProcessFailedKind.RenderProcessExited:
                Later(() => Stand(TabProblem.ProcessEnded));
                break;
            case CoreWebView2ProcessFailedKind.UtilityProcessExited when !arrived.Task.IsCompleted:
                // The one that fetches the page, and the page with it. The browser starts another, but asks for nothing again.
                Later(owner.StartsAnew);
                break;
            case CoreWebView2ProcessFailedKind.RenderProcessUnresponsive:
                Later(() => Stand(problem ?? TabProblem.NotResponding));
                break;
        }
    }

    private void Failed(Exception exception)
    {
        if (Closed)
        {
            // Closed in the middle of its work: what it still wanted to use was gone. That is no fault.
            return;
        }

        PageFaults.Write(log, exception);
        Stand(TabProblem.PageFailed);
    }

    private void Stand(TabProblem? now)
    {
        arrived.TrySetResult();
        problem = now;
        owner.Stands(now);
    }
}
