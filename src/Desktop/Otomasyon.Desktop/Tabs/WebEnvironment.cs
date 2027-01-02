using System.IO;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;

namespace Otomasyon.Desktop.Tabs;

/// <summary>
/// The browser behind all tabs: one environment for the program, in one fixed folder, because in a new folder the browser would load its own parts
/// again at every start. Used on the UI thread. Whatever asks for it gets a <see cref="WebStartException"/> where it cannot be had, and may ask again.
/// </summary>
public sealed class WebEnvironment
{
    /// <summary>
    /// The first runtime with MemoryUsageTargetLevel, the newest of the calls made here. The runtime keeps itself up to date, so an older one is only
    /// found where somebody has switched that off.
    /// </summary>
    public const string LowestRuntime = "114.0.1823.32";

    /// <summary>A start takes a second or two. Without an end it is when a browser process outlived a program that was killed and still holds the folder.</summary>
    public static readonly TimeSpan StartLimit = TimeSpan.FromSeconds(60);

    /// <summary>So long a page may take to its first drawing when the browser is there.</summary>
    internal TimeSpan PageLimit { get; init; } = StartLimit;

    private readonly string[] folders;
    private readonly ILogger<WebEnvironment> log;
    private int used;
    private bool cleaned;
    private Task<CoreWebView2Environment>? current;

    /// <param name="folder">The browser's own folder. Nothing of a page comes to lie in it.</param>
    public WebEnvironment(string folder, ILogger<WebEnvironment> log)
    {
        folders = [folder, folder + "-2"];
        this.log = log;
    }

    /// <summary>The environment for the next web view; made by the first who asks. Asked before the first tab is opened, it says early what is missing.</summary>
    public Task<CoreWebView2Environment> GetAsync()
    {
        if (current is null or { IsFaulted: true })
        {
            current = MakeAsync(folders[used]);
        }

        return current;
    }

    /// <summary>Starts a web view, and the browser where it is not running yet.</summary>
    /// <param name="open">Makes the view in the environment it gets.</param>
    /// <param name="owner">Where a failure is written.</param>
    /// <param name="closing">
    /// Closing ends the wait. The control does not always end a start in which it is disposed: the limit would run out, and a browser that is well would be
    /// taken for one that does not start.
    /// </param>
    /// <returns>Why there is none; null when there is one, and when it was closed meanwhile.</returns>
    internal async Task<TabProblem?> StartViewAsync(Func<Task<CoreWebView2Environment>, Task> open, ILogger owner, CancellationToken closing)
    {
        var environment = GetAsync();
        try
        {
            await open(environment).WaitAsync(StartLimit, closing);
            return null;
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested)
        {
            return null;
        }
        catch (TimeoutException)
        {
            NotInTime(environment);
            return TabProblem.NotStartedInTime;
        }
        catch (WebStartException exception)
        {
            owner.LogError(exception, "A tab cannot start.");
            return exception.Problem;
        }
        catch (Exception exception)
        {
            owner.LogError(exception, "A tab cannot start.");
            // It may be the browser's environment that is broken. The next start makes one of its own.
            Ended(environment);
            return TabProblem.NotStarted;
        }
    }

    /// <summary>Nothing says that a page does not come: without this the tab would stand there for ever, on its way.</summary>
    /// <param name="arrived">Ends when the page is there, or when it is known why it is not.</param>
    /// <returns>Whether the time for it is over; not when it was closed meanwhile.</returns>
    internal async Task<bool> IsLateAsync(Task arrived, ILogger owner, CancellationToken closing)
    {
        try
        {
            await arrived.WaitAsync(PageLimit, closing);
            return false;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (TimeoutException)
        {
            owner.LogError("A page was not there within {Limit}.", PageLimit);
            return true;
        }
    }

    /// <summary>The start from this environment did not end in time. The next one uses the other folder, which nobody holds.</summary>
    internal void NotInTime(Task<CoreWebView2Environment> environment)
    {
        if (environment == current)
        {
            log.LogError("The browser did not start within {Limit} in {Folder}; the next start uses the other folder.", StartLimit, folders[used]);
            used = 1 - used;
            current = null;
        }
    }

    /// <summary>Its browser process is gone, and the environment with it.</summary>
    internal void Ended(Task<CoreWebView2Environment> environment)
    {
        if (environment == current)
        {
            current = null;
        }
    }

    private async Task<CoreWebView2Environment> MakeAsync(string target)
    {
        CheckRuntime();
        await Task.Run(() => Prepare(target));
        return await CoreWebView2Environment.CreateAsync(null, target, new CoreWebView2EnvironmentOptions
        {
            Language = "tr-TR",
            // It would load parts for shopping, speech and translation from the Internet, 20 MB and more.
            AdditionalBrowserArguments = "--disable-component-update",
            // Its dumps of a crash hold memory of the program: they are not sent to Microsoft, and deleted below.
            IsCustomCrashReportingEnabled = true,
        });
    }

    private static void CheckRuntime()
    {
        string installed;
        try
        {
            installed = CoreWebView2Environment.GetAvailableBrowserVersionString();
        }
        catch (WebView2RuntimeNotFoundException exception)
        {
            throw new WebStartException(TabProblem.RuntimeMissing, exception);
        }

        if (CoreWebView2Environment.CompareBrowserVersions(installed, LowestRuntime) < 0)
        {
            throw new WebStartException(TabProblem.RuntimeTooOld);
        }
    }

    private void Prepare(string target)
    {
        try
        {
            Directory.CreateDirectory(target);
            using var probe = new FileStream(Path.Combine(target, "deneme"), FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new WebStartException(TabProblem.FolderNotWritable, exception);
        }

        if (!cleaned)
        {
            cleaned = true;
            foreach (var each in folders)
            {
                DeleteDumps(Path.Combine(each, "EBWebView", "Crashpad", "reports"));
            }
        }
    }

    private void DeleteDumps(string reports)
    {
        try
        {
            foreach (var dump in Directory.Exists(reports) ? Directory.EnumerateFiles(reports) : [])
            {
                File.Delete(dump);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(exception, "The browser's crash dumps in {Folder} could not be deleted.", reports);
        }
    }
}
