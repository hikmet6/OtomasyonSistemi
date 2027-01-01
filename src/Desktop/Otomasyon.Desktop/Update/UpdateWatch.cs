using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.Settings;
using Otomasyon.Desktop.Start;

namespace Otomasyon.Desktop.Update;

/// <summary>
/// Asks the server for its version again and again, and says what the window shows of the answers. It follows the server in the settings: another one is asked from
/// the next check on, and what the one before had ready counts for nothing. Used on the thread of the window, and its event comes there.
/// </summary>
/// <param name="make">Makes what looks for updates at a server.</param>
/// <param name="options">What the program was started with, and is again after an update.</param>
internal sealed class UpdateWatch(DesktopSettings settings, Func<Uri, ProgramUpdates> make, StartOptions options, IUiThread ui, TimeProvider clock) : IDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(30);

    /// <summary>How long "Sonra" lasts. Not for ever: a program that stays open for weeks would fall behind its server.</summary>
    public static readonly TimeSpan LaterLasts = TimeSpan.FromHours(4);

    private ITimer? timer;
    private Uri? server;
    private ProgramUpdates? updates;

    /// <summary>The last check that was begun. It never fails.</summary>
    private Task running = Task.CompletedTask;
    private string? laterVersion;
    private DateTimeOffset laterUntil;

    /// <summary>Something below changed, or may have.</summary>
    public event Action? Changed;

    public UpdateStatus Status => updates?.Status ?? new UpdateStatus(UpdateState.NotChecked);

    public DateTimeOffset? LastChecked => updates?.LastChecked;

    public bool IsChecking { get; private set; }

    /// <summary>See <see cref="ProgramUpdates.ReadyVersion"/>.</summary>
    public string? ReadyVersion => updates?.ReadyVersion;

    /// <summary>See <see cref="ProgramUpdates.TriedInVain"/>.</summary>
    public bool TriedInVain => updates?.TriedInVain ?? false;

    /// <summary>It is ready, and the person has not just put it off.</summary>
    public bool IsOffered => ReadyVersion is { } version && (version != laterVersion || clock.GetUtcNow() >= laterUntil);

    /// <summary>Checks now, and from now on every half hour.</summary>
    public void Begin()
    {
        timer = clock.CreateTimer(_ => Check(), null, Interval, Interval);
        Check();
    }

    /// <summary>One that is under way is enough.</summary>
    public void Check()
    {
        if (settings.Server is not { } wanted)
        {
            return;
        }

        if (wanted != server)
        {
            Follow(wanted);
        }
        else if (IsChecking)
        {
            return;
        }

        if (Status.State == UpdateState.NeverUpdates)
        {
            IsChecking = false;
            Changed?.Invoke();
            return;
        }

        CheckAt(updates!, running);
    }

    /// <summary>The person wants to know: what they have put off is offered again.</summary>
    public void CheckNow()
    {
        laterVersion = null;
        Check();
    }

    /// <summary>"Sonra".</summary>
    public void PutOff()
    {
        (laterVersion, laterUntil) = (ReadyVersion, clock.GetUtcNow() + LaterLasts);
        Changed?.Invoke();
    }

    /// <summary>See <see cref="ProgramUpdates.RestartsByItself"/>.</summary>
    public bool RestartsByItself(bool workspaceOpen, bool passwordBeingTyped) => updates?.RestartsByItself(workspaceOpen, passwordBeingTyped) ?? false;

    /// <summary>See <see cref="ProgramUpdates.TryRestart"/>: after a true the program ends now.</summary>
    /// <param name="staysBehind">It comes back in the taskbar and leaves the keyboard where it is.</param>
    public bool TryRestart(bool staysBehind) => updates?.TryRestart(options.ForRestart(staysBehind)) ?? false;

    public void Dispose()
    {
        timer?.Dispose();
        Leave();
    }

    private void Follow(Uri next)
    {
        Leave();
        (server, updates) = (next, make(next));
        updates.Changed += Tell;
    }

    private void Leave()
    {
        if (updates is not null)
        {
            updates.Changed -= Tell;
            updates.Dispose();
            updates = null;
        }
    }

    private async void CheckAt(ProgramUpdates current, Task before)
    {
        IsChecking = true;
        Changed?.Invoke();
        // Of the server before: both put their packages into one folder.
        await before;
        if (current != updates)
        {
            return;
        }

        running = current.CheckAsync();
        await running;
        if (current == updates)
        {
            IsChecking = false;
            Changed?.Invoke();
        }
    }

    /// <summary>On whatever thread the check runs.</summary>
    private void Tell() => ui.Post(() => Changed?.Invoke());
}
