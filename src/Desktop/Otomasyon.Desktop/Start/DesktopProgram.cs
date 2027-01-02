using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Device;
using Otomasyon.Desktop.Logging;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Update;
using Otomasyon.Desktop.Windows;

namespace Otomasyon.Desktop.Start;

/// <summary>
/// The program from its start to its end. The order of the start: what it was started with, the folder everything is kept in, whether it is the only one there,
/// the log, the errors nobody catches, the core, and the window last.
/// </summary>
internal sealed class DesktopProgram(Surroundings surroundings) : IDisposable
{
    private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;

    /// <summary>What has to be given back, the newest last.</summary>
    private readonly Stack<IDisposable> made = [];

    /// <summary>Null until the start came that far.</summary>
    public MainWindow? Window { get; private set; }

    public void Start()
    {
        ILogger? log = null;
        try
        {
            if (Begin(ref log) is { } problem)
            {
                Show(problem);
            }
        }
        catch (Exception exception)
        {
            log?.LogCritical(exception, "The program cannot start");
            Show(Problem.NotStarted);
        }
    }

    /// <summary>Windows shuts down. Asks nothing, and returns when everybody is signed out or the time for it is over.</summary>
    public void EndNow() => Window?.EndNow();

    public void Dispose()
    {
        while (made.TryPop(out var last))
        {
            last.Dispose();
        }
    }

    private Problem? Begin(ref ILogger? log)
    {
        var options = StartOptions.Read(surroundings.Arguments);
        var folder = new DataFolder(options.DataFolder);
        if (folder.Prepare() is { } problem)
        {
            return Problem.Of(problem, folder.Root);
        }

        // First in and so last out: while anything of this one still writes in the folder, no other may begin there.
        if (surroundings.TakePlace(folder.Root, out var other) is not { } instance)
        {
            if (other != OtherInstance.Shown)
            {
                // Otherwise nothing at all would come of the double click.
                return Problem.Of(other!.Value);
            }

            surroundings.End();
            return null;
        }

        made.Push(instance);
        var file = new LogFileProvider(folder.Log);
        made.Push(file);
        var logs = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Information).AddProvider(file));
        made.Push(logs);
        log = logs.CreateLogger<DesktopProgram>();
        options.LogIgnored(log);
        var errors = new UnhandledErrors(ui, logs.CreateLogger<UnhandledErrors>(), file.WriteOut);
        made.Push(errors);

        var version = typeof(DesktopProgram).Assembly.GetName().Version!.ToString(3);
        log.LogInformation("Version {Version} starts", version);
        var clock = new UiTimeProvider(ui);
        var thread = new WindowThread(ui);
        var core = new DesktopCore(new DesktopHost
        {
            DataFolder = folder.Root,
            Version = version,
            Computer = new DeviceTokenFile(folder.DeviceToken, logs.CreateLogger<DeviceTokenFile>()),
            Ui = thread,
            Clock = clock,
            Logs = logs,
            AddTabServices = services => TabServices.Add(
                services, new Questions(window => surroundings.ShowOver(window, Window!)), request => surroundings.AskPlace(request, Window!)),
        });
        made.Push(core);
        if (core.Settings.Server is null && surroundings.PackagedServer is { } packaged)
        {
            core.Settings.Server = packaged;
        }

        var updateLog = logs.CreateLogger<ProgramUpdates>();
        var updates = new UpdateWatch(
            core.Settings, server => new ProgramUpdates(server, surroundings.UpdateKey(), surroundings.Installation(), updateLog), options, thread, clock);
        made.Push(updates);

        var browser = new WebEnvironment(folder.WebView, logs.CreateLogger<WebEnvironment>());
        var place = new WindowPlacement(folder.WindowPlacement, logs.CreateLogger<WindowPlacement>());
        var window = new MainWindow(new ProgramParts
        {
            Core = core,
            MakeView = workspace => new WorkspaceView(core, workspace, browser, version),
            MakeBrowser = () => surroundings.MakeBrowser(browser),
            Outside = new OutsidePrograms(logs.CreateLogger<OutsidePrograms>()),
            Folder = folder,
            Version = version,
            PackagedServer = surroundings.PackagedServer,
            Updates = updates,
            Clock = clock,
            Log = logs.CreateLogger<MainWindow>(),
            ShowOver = surroundings.ShowOver,
            IsInFront = surroundings.IsInFront,
            SavePlace = place.Save,
        });
        errors.Raised += window.SayError;
        var back = new BackAgain(clock);
        made.Push(back);
        back.Happened += core.Workspaces.BackAgain;
        back.Happened += window.BackAgain;
        // While nobody is at work no live connection tells of it, and the clock of the checks stood still as long as the computer slept.
        back.Happened += updates.Check;

        if (options.StaysBehind)
        {
            surroundings.ShowBehind(window, place);
        }
        else
        {
            surroundings.Show(window, place);
        }

        window.Closed += (_, _) => surroundings.End();
        Window = window;
        window.MakeBrowserReady();
        updates.Begin();
        instance.Answer(ui, window.ComeToFront);
        return null;
    }

    private void Show(Problem problem)
    {
        // What was made by then is in the way of the next try, which begins from the beginning.
        Dispose();
        var window = new ProblemWindow(problem);
        window.Closed += (_, _) =>
        {
            if (window.IsAgain)
            {
                Start();
            }
            else
            {
                surroundings.End();
            }
        };
        surroundings.Show(window, null);
    }
}
