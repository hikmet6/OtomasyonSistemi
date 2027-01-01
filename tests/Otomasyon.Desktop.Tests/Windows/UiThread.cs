using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Otomasyon.Desktop.Tests.Windows;

/// <summary>
/// A thread as the window has it in the program: an apartment of its own and a dispatcher that runs until the end of the test. It stands on a desktop of
/// Windows that is never switched to: what a test shows there is as real as anywhere, but nobody sees it, and it takes the keys from nobody who works at this
/// computer meanwhile. Tests that give a window the focus share one: from the third such thread of a program on, Windows takes two seconds for it there.
/// </summary>
public sealed class UiThread : IDisposable
{
    private const uint AllRights = 0x10000000;
    private const uint ForEver = uint.MaxValue;

    private static readonly nint Desktop = CreateDesktop($"otomasyon-tests-{Environment.ProcessId}", 0, 0, 0, AllRights, 0);

    private readonly ThreadStart body;
    private readonly nint thread;

    public UiThread()
    {
        var running = new TaskCompletionSource<Dispatcher>();
        body = () =>
        {
            if (!SetThreadDesktop(Desktop))
            {
                running.SetException(new Win32Exception());
                return;
            }

            Thread.CurrentThread.TrySetApartmentState(ApartmentState.STA);
            running.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        };

        // Not a thread of .NET: one of those that is to be an apartment has a hidden window from its first moment, and with a window it can change its desktop no more.
        thread = CreateThread(0, 0, Marshal.GetFunctionPointerForDelegate(body), 0, 0, 0);
        Dispatcher = running.Task.GetAwaiter().GetResult();
    }

    public Dispatcher Dispatcher { get; }

    public void Run(Action work) => Dispatcher.Invoke(work);

    public T Run<T>(Func<T> work) => Dispatcher.Invoke(work);

    /// <summary>Everything that waited for the thread until now has had its turn.</summary>
    public void Settle() => Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    public void Dispose()
    {
        Dispatcher.InvokeShutdown();
        WaitForSingleObject(thread, ForEver);
        CloseHandle(thread);
        GC.KeepAlive(body); // Windows knows only its address.
    }

    [DllImport("user32.dll", EntryPoint = "CreateDesktopW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateDesktop(string name, nint device, nint mode, uint flags, uint rights, nint security);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetThreadDesktop(nint desktop);

    [DllImport("kernel32.dll")]
    private static extern nint CreateThread(nint security, nint stack, nint body, nint parameter, uint flags, nint id);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(nint handle, uint milliseconds);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
}
