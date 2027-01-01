using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;
using Otomasyon.Web.Ui.Excel;

namespace Otomasyon.Desktop.Tabs;

/// <summary>
/// A PDF in a web view of its own, shown by the browser's own viewer. Its bytes come from the memory of the program: the browser asks for an address of ours
/// that nobody else has, and is answered here. None of our pages runs in it. It lives once, like <see cref="PageHost"/>.
/// </summary>
/// <param name="stands">Hears that the file is shown (null), or why it is not.</param>
internal sealed class DocumentHost(WebEnvironment environment, ExcelFile file, IOutsidePrograms outside, Action<TabProblem?> stands, ILogger log)
{
    /// <summary>A name of its own for every time, and the file's at its end: Windows calls the print job by that.</summary>
    private readonly string address = new Uri(PageLink.App, $"belge/{Guid.NewGuid():N}/{Uri.EscapeDataString(file.FileName)}").AbsoluteUri;

    private readonly CancellationTokenSource closing = new();

    private Task<CoreWebView2Environment>? browser;
    private ulong? shown;

    public PageControl View { get; } = new();

    private bool Closed => closing.IsCancellationRequested;

    public async Task StartAsync()
    {
        if (await environment.StartViewAsync(OpenAsync, log, closing.Token) is { } reason)
        {
            Close();
            stands(reason);
        }
    }

    /// <summary>The print window of the browser, over the file.</summary>
    public void Print() => View.CoreWebView2.ShowPrintUI(CoreWebView2PrintDialogKind.Browser);

    /// <summary>The control must be out of the window before this.</summary>
    public void Close()
    {
        closing.Cancel();
        View.Dispose();
    }

    private async Task OpenAsync(Task<CoreWebView2Environment> starting)
    {
        browser = starting;
        var made = await starting;
        if (Closed)
        {
            return;
        }

        var options = made.CreateCoreWebView2ControllerOptions();
        // Nothing of the file is written to the disk.
        options.IsInPrivateModeEnabled = true;
        try
        {
            await View.EnsureCoreWebView2Async(made, options);
        }
        catch (Exception) when (Closed)
        {
            // The control was disposed while it started, and gives up its start with one exception or another.
        }

        if (Closed)
        {
            return;
        }

        var web = View.CoreWebView2;
        PageHost.Set(web.Settings);
        web.Settings.IsWebMessageEnabled = false;
        // The bar above it has these, where the file is saved by the program.
        web.Settings.HiddenPdfToolbarItems = CoreWebView2PdfToolbarItems.Save | CoreWebView2PdfToolbarItems.SaveAs | CoreWebView2PdfToolbarItems.Print
            | CoreWebView2PdfToolbarItems.FullScreen | CoreWebView2PdfToolbarItems.MoreSettings;
        Listen(web, made);
        FollowVisibility(web);
        View.IsVisibleChanged += (_, _) =>
        {
            if (!Closed)
            {
                FollowVisibility(web);
            }
        };
        web.Navigate(address);
    }

    private void Listen(CoreWebView2 web, CoreWebView2Environment made)
    {
        web.AddWebResourceRequestedFilter(PageLink.App + "*", CoreWebView2WebResourceContext.All);
        web.WebResourceRequested += (_, request) => request.Response = request.Request.Uri == address
            ? made.CreateWebResourceResponse(new MemoryStream(file.Content, writable: false), 200, "OK", "Content-Type: application/pdf\r\nCache-Control: no-store")
            : made.CreateWebResourceResponse(null, 404, "Not Found", "");
        web.NavigationStarting += (_, move) =>
        {
            if (shown is null && move.Uri == address)
            {
                shown = move.NavigationId;
                return;
            }

            move.Cancel = true;
            Leave(move.Uri);
        };
        web.NavigationCompleted += (_, end) =>
        {
            if (end.NavigationId == shown)
            {
                Later(() => Arrive(end));
            }
        };
        web.NewWindowRequested += (_, window) =>
        {
            window.Handled = true;
            Leave(window.Uri);
        };
        web.DownloadStarting += (_, download) => PageHost.Refuse(download);
        web.ContextMenuRequested += (_, menu) => PageMenu.CutDown(menu);
        web.ProcessFailed += (_, failed) => ProcessFailed(failed);
    }

    /// <summary>As the pages do it: hidden, its memory may be given to others.</summary>
    private void FollowVisibility(CoreWebView2 web)
    {
        try
        {
            web.MemoryUsageTargetLevel = View.IsVisible ? CoreWebView2MemoryUsageTargetLevel.Normal : CoreWebView2MemoryUsageTargetLevel.Low;
        }
        catch (Exception exception) when (exception is InvalidOperationException or COMException)
        {
            // The browser has ended, and the event that says so has come or is on the way.
        }
    }

    private void Arrive(CoreWebView2NavigationCompletedEventArgs end)
    {
        if (!end.IsSuccess)
        {
            log.LogError("The browser did not show a file: {Error}.", end.WebErrorStatus);
        }

        stands(end.IsSuccess ? null : TabProblem.NotStarted);
    }

    /// <summary>A link of the file. It stands beside the screens and leads to none of them.</summary>
    private void Leave(string uri)
    {
        var link = PageLink.Of(uri);
        if (link.Target == LinkTarget.Outside)
        {
            Later(() => outside.Open(link.Address));
        }
    }

    private void ProcessFailed(CoreWebView2ProcessFailedEventArgs failed)
    {
        log.LogError("A process of the browser failed under a file: {Kind}, {Reason}, exit code {Code}.", failed.ProcessFailedKind, failed.Reason, failed.ExitCode);
        switch (failed.ProcessFailedKind)
        {
            case CoreWebView2ProcessFailedKind.BrowserProcessExited:
                environment.Ended(browser!);
                Later(() => stands(TabProblem.ProcessEnded));
                break;
            // That of the page around the viewer. The viewer and what draws the file have each one of their own, and the browser says nothing when one of
            // those ends: a grey face stands in the tab, and "Yenile" in the menu of the tab brings the file back.
            case CoreWebView2ProcessFailedKind.RenderProcessExited:
                Later(() => stands(TabProblem.ProcessEnded));
                break;
        }
    }

    /// <summary>See <see cref="PageHost"/>: what comes of an event may open a window, which the web view does not bear inside it.</summary>
    private void Later(Action work) => View.Dispatcher.BeginInvoke(() =>
    {
        if (!Closed)
        {
            work();
        }
    });
}
