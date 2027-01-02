using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Tests.Core;
using Otomasyon.Web.Http;
using Otomasyon.Web.Ui;
using Otomasyon.Web.Ui.Excel;

namespace Otomasyon.Desktop.Tests.Tabs;

/// <summary>
/// A window for tests with real web views, on a thread of its own. It stands on the screen of whoever runs them, for all to see, so every test that uses it is
/// explicit: it runs only when it is asked for. It is never active and runs at low priority, and no test may ask for the keyboard
/// (<see cref="TabView.TakeFocus"/>): Windows would give this window what the person is typing. The pages are the real ones over a server that answers nothing.
/// </summary>
internal sealed class TabStage
{
    /// <summary>The tests that use it run one after another: each starts a browser.</summary>
    public const string Collection = "web views";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly Grid room = new();
    private readonly Window window;
    private readonly HashSet<int> browsers = [];

    /// <summary>Answers that never come: let go, they would.</summary>
    private readonly List<CoreWebView2Deferral> held = [];

    private TabStage()
    {
        window = new Window
        {
            Title = "Otomasyon denemesi: sekme testleri", Content = room, Left = 0, Top = 0, Width = 900, Height = 600,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false,
        };
        Services = MakeServices();
        Browser = new WebEnvironment(Folder, Services.GetRequiredService<ILogger<WebEnvironment>>());
    }

    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "otomasyon-sekme-" + Guid.NewGuid().ToString("N"));

    public WebEnvironment Browser { get; private set; }

    public ServiceProvider Services { get; }

    /// <summary>What was written to the log, from warnings up.</summary>
    public ConcurrentQueue<string> Log { get; } = [];

    /// <summary>What went to the computer's own programs.</summary>
    public List<string> Outside { get; } = [];

    /// <summary>What the server answers the pages; nothing useful, until a test says otherwise.</summary>
    public Func<Task<HttpResponseMessage>> Server { get; set; } = () => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

    /// <summary>Runs a test on a window's thread and takes its window, its browser and its folder away afterwards.</summary>
    public static async Task RunAsync(Func<TabStage, Task> test)
    {
        Assert.SkipUnless(HasRuntime(), "This computer has no WebView2 runtime.");
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    await PlayAsync(test);
                    done.SetResult();
                }
                catch (Exception exception)
                {
                    done.SetException(exception);
                }

                dispatcher.InvokeShutdown();
            });
            Dispatcher.Run();
        })
        { IsBackground = true, Priority = ThreadPriority.BelowNormal };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task.WaitAsync(TimeSpan.FromMinutes(2));
    }

    private static async Task PlayAsync(Func<TabStage, Task> test)
    {
        var stage = new TabStage();
        stage.window.Show();
        try
        {
            await test(stage);
        }
        finally
        {
            foreach (var view in stage.room.Children.OfType<ITabView>().ToList())
            {
                await stage.CloseAsync(view);
            }

            stage.window.Close();
            await stage.Services.DisposeAsync();
            // Gone, a browser lets go of its folder.
            foreach (var browser in stage.browsers)
            {
                await EndedAsync(browser);
            }

            await DeleteAsync(stage.Folder);
            await DeleteAsync(stage.Folder + "-2");
        }
    }

    public TabView Open(StageFrame frame, Visibility visibility = Visibility.Visible)
    {
        var view = new TabView(Browser, Services, frame) { Visibility = visibility };
        room.Children.Add(view);
        return view;
    }

    /// <summary>Opens a tab whose page never comes. It is there when the browser has been told not to fetch it.</summary>
    /// <param name="limit">So long the tab waits for it.</param>
    public async Task<TabView> OpenLostAsync(StageFrame frame, TimeSpan limit)
    {
        Browser = new WebEnvironment(Folder, Services.GetRequiredService<ILogger<WebEnvironment>>()) { PageLimit = limit };
        var view = Open(frame);
        var lost = new TaskCompletionSource();
        var control = (WebView2)view.Child!;
        control.CoreWebView2InitializationCompleted += (_, _) => control.CoreWebView2.NavigationStarting += (_, move) =>
        {
            browsers.Add((int)control.CoreWebView2.BrowserProcessId);
            move.Cancel = true;
            lost.TrySetResult();
        };
        await lost.Task.WaitAsync(Patience);
        return view;
    }

    /// <summary>Opens a tab with a file.</summary>
    public DocumentView Open(WorkspaceTab tab, Visibility visibility = Visibility.Visible)
    {
        var view = new DocumentView(Browser, Services, tab) { Visibility = visibility };
        view.StartingChanged += () =>
        {
            // Given up, it has none any more that could be asked.
            if (view is { IsStarting: false, Problem: null, Page.Child: WebView2 { CoreWebView2: { } web } })
            {
                browsers.Add((int)web.BrowserProcessId);
            }
        };
        room.Children.Add(view);
        return view;
    }

    /// <summary>Opens a tab with a file that the browser asks for and never gets.</summary>
    /// <param name="limit">So long the tab waits for it.</param>
    public async Task<DocumentView> OpenLostAsync(WorkspaceTab tab, TimeSpan limit)
    {
        Browser = new WebEnvironment(Folder, Services.GetRequiredService<ILogger<WebEnvironment>>()) { PageLimit = limit };
        var view = Open(tab);
        var lost = new TaskCompletionSource<CoreWebView2Deferral>();
        var control = (WebView2)view.Page.Child;
        control.CoreWebView2InitializationCompleted += (_, _) => control.CoreWebView2.WebResourceRequested += (_, request) => lost.TrySetResult(request.GetDeferral());
        held.Add(await lost.Task.WaitAsync(Patience));
        browsers.Add((int)control.CoreWebView2.BrowserProcessId);
        return view;
    }

    /// <summary>Opens a tab and waits until its page is drawn.</summary>
    public async Task<TabView> OpenDrawnAsync(StageFrame frame, Visibility visibility = Visibility.Visible)
    {
        var view = Open(frame, visibility);
        await DrawnAsync(view, frame);
        return view;
    }

    /// <summary>Waits for the page the tab shows now: its root has told the frame, and the loading words are gone.</summary>
    /// <param name="load">Which load of the page it is, counted from one.</param>
    public async Task DrawnAsync(TabView view, StageFrame frame, int load = 1)
    {
        await UntilAsync(() => frame.Loads.Count == load, "the page's root");
        browsers.Add(BrowserOf(view));
        await UntilAsync(async () => await JsAsync(view, "!!document.querySelector('.page-loading')") == "false", "the first drawing");
    }

    /// <summary>
    /// What a screen reader comes to in the window first, as kind and name. It is asked from outside the thread of the window, as a screen reader asks.
    /// </summary>
    public Task<List<string>> SpokenAsync()
    {
        var handle = new WindowInteropHelper(window).Handle;
        return Task.Run(() =>
        {
            List<string> spoken = [];
            var all = TreeWalker.ControlViewWalker;
            for (var part = all.GetFirstChild(AutomationElement.FromHandle(handle)); part is not null; part = all.GetNextSibling(part))
            {
                spoken.Add($"{part.Current.ControlType.ProgrammaticName} {part.Current.ClassName} '{part.Current.Name}'");
            }

            return spoken;
        });
    }

    public async Task CloseAsync(ITabView view)
    {
        room.Children.Remove(view.Element);
        await view.CloseAsync();
    }

    public static CoreWebView2 Web(TabView view) => ((WebView2)view.Child!).CoreWebView2;

    public static int BrowserOf(TabView view) => (int)Web(view).BrowserProcessId;

    /// <summary>The result as JSON, as the browser gives it.</summary>
    public static Task<string> JsAsync(TabView view, string script) => Web(view).ExecuteScriptAsync(script);

    /// <summary>A command to the browser itself, as its developer tools give it: this way a press counts as the person's.</summary>
    public static Task CommandAsync(TabView view, string method, object arguments) => Web(view).CallDevToolsProtocolMethodAsync(method, JsonSerializer.Serialize(arguments));

    /// <summary>Presses a mouse button on the element. <paramref name="modifiers"/>: 2 is Ctrl, 8 is Shift.</summary>
    public static async Task PressAsync(TabView view, string selector, string button = "left", int modifiers = 0)
    {
        var place = JsonSerializer.Deserialize<double[]>(await JsAsync(view, $$"""
            (() => { const r = document.querySelector({{JsonSerializer.Serialize(selector)}}).getBoundingClientRect(); return [r.x + r.width / 2, r.y + r.height / 2]; })()
            """))!;
        foreach (var type in new[] { "mouseMoved", "mousePressed", "mouseReleased" })
        {
            await CommandAsync(view, "Input.dispatchMouseEvent", new { type, x = place[0], y = place[1], button, clickCount = 1, modifiers });
        }
    }

    public static Task UntilAsync(Func<bool> condition, string what) => UntilAsync(() => Task.FromResult(condition()), what);

    public static async Task UntilAsync(Func<Task<bool>> condition, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!await condition())
        {
            if (clock.Elapsed > Patience)
            {
                throw new TimeoutException(string.Create(CultureInfo.InvariantCulture, $"Waited {Patience.TotalSeconds} s for: {what}."));
            }

            await Task.Delay(20);
        }
    }

    /// <summary>Waits until a process has ended by itself.</summary>
    public static async Task EndedAsync(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            await process.WaitForExitAsync().WaitAsync(Patience);
        }
        catch (ArgumentException)
        {
            // Ended already.
        }
    }

    public static void Kill(int id)
    {
        using var process = Process.GetProcessById(id);
        process.Kill();
    }

    private static bool HasRuntime()
    {
        try
        {
            return CoreWebView2Environment.GetAvailableBrowserVersionString() is not null;
        }
        catch (WebView2RuntimeNotFoundException)
        {
            return false;
        }
    }

    /// <summary>The smaller processes of the browser let go of its files a moment after it.</summary>
    private static async Task DeleteAsync(string folder)
    {
        for (var turn = 0; Directory.Exists(folder) && turn < 50; turn++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(100);
            }
        }
    }

    private ServiceProvider MakeServices()
    {
        var services = new ServiceCollection();
        // Finished before it comes here, as the program's own is.
        services.AddSingleton(LoggerFactory.Create(log => log.AddProvider(new LogLines(Log)).SetMinimumLevel(LogLevel.Warning)));
        services.AddSingleton<IOutsidePrograms>(new Programs(Outside));
        services.AddTabViews();
        services.AddSingleton(System.Reflection.DispatchProxy.Create<IFileDownloader, Uncalled>());
        services.AddAuthorizationCore();
        services.AddOtomasyonUi();
        services.AddOtomasyonApiClients(_ => new HttpClient(new Answers(() => Server())) { BaseAddress = new Uri("https://localhost") });
        services.AddScoped<CompanyLogo>();
        services.AddCascadingAuthenticationState();
        services.AddSingleton<AuthenticationStateProvider, Somebody>();
        services.AddScoped<Trace>();
        return services.BuildServiceProvider();
    }

    /// <summary>One in every scope of a page; it knows whether the page has ended.</summary>
    public sealed class Trace : IAsyncDisposable
    {
        public bool Disposed { get; private set; }

        /// <summary>How long it takes to its end.</summary>
        public Task Ending { get; set; } = Task.CompletedTask;

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return new(Ending);
        }
    }

    private sealed class Programs(List<string> outside) : IOutsidePrograms
    {
        public void Open(string address) => outside.Add(address);
    }

    /// <summary>Signed in, and may see only what everybody may.</summary>
    private sealed class Somebody : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "deneme")], "test"))));
    }

    private sealed class Answers(Func<Task<HttpResponseMessage>> server) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => server();
    }
}

/// <summary>The web view tests after all others and one after another, so the computer stays usable and the browser is not late.</summary>
[CollectionDefinition(TabStage.Collection, DisableParallelization = true)]
public sealed class TabStageCollection;
