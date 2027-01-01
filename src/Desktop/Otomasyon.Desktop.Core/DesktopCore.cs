using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Core.Sessions;
using Otomasyon.Desktop.Core.Settings;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Http;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Desktop.Core;

/// <summary>
/// The desktop app without its window. The program makes one at its start and shows what is in it; everything in it is used on the UI thread.
/// </summary>
public sealed class DesktopCore : IDisposable
{
    private readonly ConnectionPool pool;

    public DesktopCore(DesktopHost host)
        : this(
            host,
            new ConnectionPool(UserAgent.OfThisComputer(host.Version)),
            session => new SignalRLiveTransport(new Uri(session.Server, LiveWire.Path), session.Identify))
    {
    }

    internal DesktopCore(DesktopHost host, ConnectionPool pool, Func<DesktopSession, ILiveTransport> connect)
    {
        this.pool = pool;
        Settings = new DesktopSettings(host.DataFolder, host.Logs.CreateLogger<DesktopSettings>());
        SignIn = new DesktopSignIn(Settings, host.Computer, pool, host.Ui, host.Clock, host.Logs);
        Workspaces = new Workspaces(host, Settings, SignIn, connect);
    }

    public DesktopSettings Settings { get; }

    public DesktopSignIn SignIn { get; }

    public Workspaces Workspaces { get; }

    /// <summary>After <see cref="People.Workspaces.CloseAllAsync"/>: it ends the connections of everybody.</summary>
    public void Dispose() => pool.Dispose();
}
