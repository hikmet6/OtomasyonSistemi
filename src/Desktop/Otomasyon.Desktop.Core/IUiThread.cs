namespace Otomasyon.Desktop.Core;

/// <summary>
/// The thread of the window; the program around the core brings it. Everything in the core is used on it, and what arrives on another one (a
/// signal of the live connection, the end of a session, a timer) is handed over to it.
/// </summary>
public interface IUiThread
{
    /// <summary>Whether the caller is on it.</summary>
    bool IsCurrent { get; }

    /// <summary>Runs the action on it later, after everything that was handed over before; never waits for that.</summary>
    void Post(Action action);
}

internal static class UiThreadGuard
{
    /// <summary>A call from another thread would not fail by itself but spoil the state now and then, so it is refused.</summary>
    public static void Verify(this IUiThread ui)
    {
        if (!ui.IsCurrent)
        {
            throw new InvalidOperationException("The desktop app's core is used on the thread of the window only.");
        }
    }
}
