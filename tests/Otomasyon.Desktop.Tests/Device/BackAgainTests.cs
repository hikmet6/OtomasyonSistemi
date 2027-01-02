using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Otomasyon.Desktop.Device;
using Otomasyon.Desktop.Tests.Logging;
using Otomasyon.Desktop.Tests.Windows;
using Otomasyon.Desktop.Windows;

namespace Otomasyon.Desktop.Tests.Device;

[Collection(Collection)]
public sealed class BackAgainTests : IDisposable
{
    /// <summary>What Windows says here reaches the whole test program, so nobody else who listens or speaks runs at the same time.</summary>
    public const string Collection = "what Windows says of power";

    private const uint PowerBroadcast = 0x218;
    private const int Suspend = 4;
    internal const int ResumeForAPerson = 7;
    private const int PowerStatusChange = 10;
    private const int ResumeByItself = 18;

    private readonly ManualClock clock = new();
    private readonly BackAgain back;
    private int happened;

    public BackAgainTests()
    {
        back = new BackAgain(clock);
        back.Happened += () => happened++;
    }

    private delegate bool Found(nint window, nint parameter);

    public void Dispose() => back.Dispose();

    [Fact]
    public void A_burst_is_one_event_and_the_next_one_is_another()
    {
        for (var burst = 1; burst <= 2; burst++)
        {
            Power(ResumeForAPerson);
            clock.Advance(TimeSpan.FromSeconds(1));
            Power(ResumeForAPerson);
            Network();
            clock.Advance(TimeSpan.FromMilliseconds(999));
            Assert.Equal(burst - 1, happened);

            clock.Advance(TimeSpan.FromMilliseconds(1));
            Assert.Equal(burst, happened);
            clock.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal(burst, happened);
        }
    }

    /// <summary>Whether the computer that runs the tests has a network or not: an address that changes without one is none that came back.</summary>
    [Fact]
    public void A_network_that_comes_back_is_one()
    {
        Network();
        clock.Advance(TimeSpan.FromSeconds(2));

        Assert.Equal(NetworkInterface.GetIsNetworkAvailable() ? 1 : 0, happened);
    }

    /// <summary>A computer that wakes up by itself, for an update at night, has nobody in front of it yet; the other word comes when somebody is.</summary>
    [Theory]
    [InlineData(Suspend)]
    [InlineData(PowerStatusChange)]
    [InlineData(ResumeByItself)]
    public void Going_to_sleep_and_what_else_is_said_about_power_is_none(int what)
    {
        Power(what);

        Assert.Equal(0, clock.Waiting);
    }

    [Fact]
    public async Task With_the_clock_of_the_window_it_comes_on_its_thread()
    {
        using var ui = new UiThread();
        using var ofTheWindow = new BackAgain(new UiTimeProvider(ui.Dispatcher));
        var thread = new TaskCompletionSource<Thread>();
        ofTheWindow.Happened += () => thread.SetResult(Thread.CurrentThread);

        Power(ResumeForAPerson);

        Assert.Equal(ui.Dispatcher.Thread, await thread.Task.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void After_its_end_it_hears_nothing_and_says_nothing()
    {
        Power(ResumeForAPerson);
        back.Dispose();
        Power(ResumeForAPerson);
        Network();
        clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal((0, 0), (happened, clock.Waiting));
    }

    /// <summary>What Windows sends to every window on the screen; here to the one .NET listens with in this program, and to no other.</summary>
    internal static void Power(int what)
    {
        nint listener = 0;
        EnumWindows(
            (window, parameter) =>
            {
                var name = new StringBuilder(256);
                _ = GetClassName(window, name, name.Capacity);
                _ = GetWindowThreadProcessId(window, out var process);
                if (process == Environment.ProcessId && name.ToString().StartsWith(".NET-BroadcastEventWindow", StringComparison.Ordinal))
                {
                    listener = window;
                }

                return true;
            },
            0);
        Assert.NotEqual(0, listener);
        SendMessage(listener, PowerBroadcast, what, 0);
    }

    /// <summary>
    /// What .NET does when Windows says that an address has changed. To have Windows say it takes the rights of an administrator, and the network of whoever
    /// works here; so this calls the method of .NET itself, which may have another name one day.
    /// </summary>
    private static void Network()
    {
        var callback = typeof(NetworkChange).GetNestedType("AddressChangeListener", BindingFlags.NonPublic)?
            .GetMethod("AddressChangedCallback", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(callback);
        callback.Invoke(null, [Enum.ToObject(typeof(NetworkChange).Assembly.GetType("System.Net.NetworkInformation.StartIPOptions")!, 3), true]);
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(Found found, nint parameter);

    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, StringBuilder name, int size);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out int process);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, uint message, nint first, nint second);
}
