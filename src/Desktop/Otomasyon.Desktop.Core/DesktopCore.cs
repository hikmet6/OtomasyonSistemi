using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Core.Sessions;
using Otomasyon.Desktop.Core.Settings;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Http;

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
            // A session here ends itself alone, so it may hear the answers of a connection that was stopped.
            session => new SignalRLiveTransport(new Uri(session.Server, LiveWire.Path), (options, _) => session.Identify(options)))
    {
    }

    internal DesktopCore(DesktopHost host, ConnectionPool pool, Func<DesktopSession, ILiveConnection> connect)
    {
        this.pool = pool;
        Settings = new DesktopSettings(host.DataFolder, host.Logs.CreateLogger<DesktopSettings>());
        SignIn = new DesktopSignIn(Settings, host.Computer, pool, host.Ui, host.Clock, host.Logs);
        ServerCheck = new ServerCheck(pool, host.Clock, host.Logs.CreateLogger<ServerCheck>());
        Workspaces = new Workspaces(host, Settings, SignIn, connect);
    }

    public DesktopSettings Settings { get; }

    public DesktopSignIn SignIn { get; }

    public ServerCheck ServerCheck { get; }

    public Workspaces Workspaces { get; }

    /// <summary>
    /// Works with this server from now on. What is open belongs to the one before: it is all closed first, unasked (<see cref="People.Workspaces.MayLeaveAsync"/>
    /// comes before this). With the one there is nothing changes.
    /// </summary>
    /// <returns>The sign-outs at the server before. The next sign-in goes to the new one already and does not have to wait for them.</returns>
    public Task UseServerAsync(Uri address)
    {
        if (address == Settings.Server)
        {
            return Task.CompletedTask;
        }

        var signingOut = Workspaces.CloseAllAsync();
        Settings.Server = address;
        return signingOut;
    }

    /// <summary>After <see cref="People.Workspaces.CloseAllAsync"/>: it ends the connections of everybody.</summary>
    public void Dispose() => pool.Dispose();
}
