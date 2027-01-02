using System.IO;
using System.Net.Http;
using System.Security.Cryptography;

using Microsoft.Extensions.Logging;

using Velopack;
using Velopack.Exceptions;
using Velopack.Locators;

namespace Otomasyon.Desktop.Update;

/// <summary>
/// Keeps the program at the version of its server (ADR 0035). The server's version counts, not the newest: after a way back of the server an older
/// one is taken the same way. Nothing here stops the program; what goes wrong is a <see cref="Status"/> and a line in the log.
/// </summary>
internal sealed partial class ProgramUpdates : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    /// <summary>For the end of a check that was broken off. Everything it waits for ends at once; only reading and writing a package takes a moment.</summary>
    private static readonly TimeSpan EndLimit = TimeSpan.FromSeconds(5);

    private readonly Uri _server;
    private readonly FeedKey? _key;
    private readonly IVelopackLocator _locator;
    private readonly ILogger<ProgramUpdates> _logger;
    private SignedUpdateSource? _source;
    private UpdateManager? _manager;
    private readonly Lock _gate = new();
    private Task _check = Task.CompletedTask;
    private volatile VelopackAsset? _ready;
    private volatile bool _triedInVain;

    /// <summary>The program ends, or has had enough of this server: no check goes on or begins.</summary>
    private volatile bool _isOver;

    /// <param name="server">The server this program works with.</param>
    /// <param name="key">The key that signs its updates; without one this copy stays as it is.</param>
    /// <param name="locator">Where this copy is installed: <see cref="VelopackLocator.Current"/>.</param>
    /// <param name="logger">The program's log.</param>
    public ProgramUpdates(Uri server, FeedKey? key, IVelopackLocator locator, ILogger<ProgramUpdates> logger)
    {
        _server = server;
        _key = key;
        _locator = locator;
        _logger = logger;
        if (key is null || locator.CurrentlyInstalledVersion is null)
        {
            Status = new UpdateStatus(UpdateState.NeverUpdates);
            return;
        }

        Reach();
    }

    /// <summary>What came out of the last check, or how far the running one is.</summary>
    public UpdateStatus Status { get; private set; } = new(UpdateState.NotChecked);

    /// <summary>When the last check ended, whatever came out of it.</summary>
    public DateTimeOffset? LastChecked { get; private set; }

    /// <summary>
    /// The version a restart puts in place; null when none is ready. It stays when a later check fails; <see cref="Status"/> then tells of that check.
    /// </summary>
    public string? ReadyVersion => _ready?.Version.ToString();

    /// <summary>The program was restarted for the version that is ready, and it did not come into place. It no longer restarts for it by itself.</summary>
    public bool TriedInVain => _ready is not null && _triedInVain;

    /// <summary>One of the properties changed. Raised on any thread.</summary>
    public event Action? Changed;

    /// <summary>Asks the server for its version and fetches it when another one runs here. A second call joins the check that is under way.</summary>
    public Task CheckAsync()
    {
        lock (_gate)
        {
            return _manager is null || _isOver || !_check.IsCompleted ? _check : _check = Task.Run(() => CheckOnceAsync(_manager));
        }
    }

    /// <summary>
    /// Whether the program restarts now without asking: while that takes nothing away from anybody, and once for a version. A version that does not
    /// come into place would otherwise restart the program for ever.
    /// </summary>
    public bool RestartsByItself(bool workspaceOpen, bool passwordBeingTyped) =>
        _ready is not null && !_triedInVain && !workspaceOpen && !passwordBeingTyped;

    /// <summary>
    /// Starts Velopack's updater, which waits for the end of this program, puts the version that is ready in place and starts the program again. It
    /// waits for a minute and then ends the program itself, so everything that has to be asked or saved comes before this call.
    /// </summary>
    /// <param name="arguments">What the program is started with again.</param>
    /// <returns>True: the caller ends the program now. False: nothing happened, <see cref="Status"/> says why.</returns>
    public bool TryRestart(string[] arguments)
    {
        if (_manager is null || _ready is not { } ready)
        {
            return false;
        }

        // Another version it brings would take the package away from the updater. If it has just come to its end with one, that one is ready now.
        EndCheck();
        ready = _ready ?? ready;
        try
        {
            // It may have been lying there for days since it was compared.
            if (!IsPackage(Path.Combine(_locator.PackagesDir!, ready.FileName), ready))
            {
                throw new UpdateStoppedException(UpdateState.DamagedPackage);
            }

            File.WriteAllText(TriedFile, ready.Version.ToString());
            _manager.WaitExitThenApplyUpdates(ready, restartArgs: arguments);
            return true;
        }
        catch (Exception exception)
        {
            _ready = null;
            Reach();
            Stop(exception);
            return false;
        }
    }

    /// <summary>A check that is under way breaks off, and nobody is told what came of it.</summary>
    public void Dispose()
    {
        _isOver = true;
        _source?.Dispose();
    }

    private void Reach()
    {
        _source = new SignedUpdateSource(_server, _key!, Patience);
        _manager = new UpdateManager(_source, new UpdateOptions { AllowVersionDowngrade = true }, _locator);
        _isOver = false;
    }

    private void EndCheck()
    {
        Dispose();
        _check.Wait(EndLimit);
    }

    private async Task CheckOnceAsync(UpdateManager manager)
    {
        try
        {
            if (await manager.CheckForUpdatesAsync() is { } update)
            {
                await PrepareAsync(manager, update);
            }
            else
            {
                _ready = null;
                File.Delete(TriedFile);
                Show(new UpdateStatus(UpdateState.UpToDate));
            }
        }
        catch (Exception) when (_isOver)
        {
            return;
        }
        catch (Exception exception)
        {
            Stop(exception);
        }

        LastChecked = DateTimeOffset.Now;
        Changed?.Invoke();
    }

    private async Task PrepareAsync(UpdateManager manager, UpdateInfo update)
    {
        var package = update.TargetFullRelease;
        var version = package.Version.ToString();
        if (_ready != package)
        {
            _ready = null;
            _triedInVain = File.Exists(TriedFile) && await File.ReadAllTextAsync(TriedFile) == version;
            if (_triedInVain)
            {
                DidNotComeIntoPlace(_logger, version);
            }

            // Velopack takes any file with the right name for the package, also one that a power cut left behind in pieces. After a try in vain it is
            // fetched anew even if it is whole, because Velopack renews its updater, the other thing that may be damaged, only after a download.
            var file = Path.Combine(_locator.PackagesDir!, package.FileName);
            if (_triedInVain || !IsPackage(file, package))
            {
                File.Delete(file);
                Show(new UpdateStatus(UpdateState.Downloading, version));
                await manager.DownloadUpdatesAsync(update, percent => Show(new UpdateStatus(UpdateState.Downloading, version, percent)));
            }

            _ready = package;
        }

        Show(new UpdateStatus(UpdateState.Ready, version));
    }

    private static bool IsPackage(string file, VelopackAsset package)
    {
        if (!File.Exists(file))
        {
            return false;
        }

        using var content = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(content)) == package.SHA256;
    }

    /// <summary>The version the program was last restarted for, until it runs. Kept beside the packages, because it has to outlive the program.</summary>
    private string TriedFile => Path.Combine(_locator.PackagesDir!, "tried-version.txt");

    private void Stop(Exception exception)
    {
        var state = StateFor(exception);
        Stopped(_logger, exception is UpdateStoppedException ? null : exception, state);
        Show(new UpdateStatus(state));
    }

    internal static UpdateState StateFor(Exception exception) => exception switch
    {
        UpdateStoppedException stopped => stopped.State,
        ChecksumFailedException => UpdateState.DamagedPackage,
        HttpRequestException or OperationCanceledException => UpdateState.NotReached,
        // ERROR_HANDLE_DISK_FULL and ERROR_DISK_FULL of Windows.
        IOException { HResult: unchecked((int)0x80070027) or unchecked((int)0x80070070) } => UpdateState.NoRoomOnDisk,
        _ => UpdateState.Failed,
    };

    private void Show(UpdateStatus status)
    {
        Status = status;
        Changed?.Invoke();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No update: {State}.")]
    private static partial void Stopped(ILogger logger, Exception? exception, UpdateState state);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The program was restarted for version {Version} and still runs another. The package is fetched anew and now waits for the person.")]
    private static partial void DidNotComeIntoPlace(ILogger logger, string version);
}
