using System.Windows.Threading;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.SignIn;
using Otomasyon.Desktop.Update;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Desktop;

/// <summary>New versions of the program (ADR 0035): where they are offered, and when the program restarts for one. Never by itself over somebody's work.</summary>
internal sealed partial class MainWindow
{
    private bool isRestarting;

    /// <summary>Nobody is in the middle of anything. A locked workspace is somebody's work too.</summary>
    private bool MayRestartByItself =>
        ending is null && asking is null && over.Count == 0 && screen is Screen.SignIn or Screen.BrowserProblem
        && parts.Updates.RestartsByItself(Workspaces.All.Count > 0, Place.Child is SignInView { IsInUse: true });

    /// <summary>Null while none is ready.</summary>
    private string? ReadyWords => parts.Updates.ReadyVersion is null ? null : UpdateTexts.Offer(parts.Updates.TriedInVain);

    private void FollowUpdates()
    {
        foreach (var view in views.Values)
        {
            OfferIn(view);
        }

        (Place.Child as SignInView)?.ShowUpdate(parts.Updates.Status, ReadyWords);
        RestartByItself();
    }

    private void OfferUpdates(WorkspaceView view)
    {
        view.RestartRequested += Restart;
        view.LaterRequested += parts.Updates.PutOff;
        OfferIn(view);
    }

    private void OfferIn(WorkspaceView view) => view.OfferUpdate(parts.Updates.IsOffered ? ReadyWords : null);

    private void OfferUpdates(SignInView view)
    {
        view.RestartWanted += Restart;
        view.UseChanged += RestartByItself;
        view.ShowUpdate(parts.Updates.Status, ReadyWords);
    }

    /// <summary>A server that gets a new version cuts the live connections, so the moment they are back is when there may be one.</summary>
    private void CheckAfterCuts(Workspace workspace)
    {
        var wasCut = false;
        workspace.Live.StateChanged += () =>
        {
            if (workspace.Live.State == LiveConnectionState.Reconnecting)
            {
                wasCut = true;
            }
            else if (workspace.Live.State == LiveConnectionState.Connected && wasCut)
            {
                wasCut = false;
                parts.Updates.Check();
            }
        };
    }

    /// <summary>The person wants it: asks what closing asks.</summary>
    private void Restart() => Leave(new LeaveWish(UpdateTexts.RestartQuestion, UpdateTexts.Restart, MayEnd: () =>
    {
        if (!TryRestart(staysBehind: false))
        {
            SayInFront(UpdateTexts.For(parts.Updates.Status));
        }

        return isRestarting;
    }));

    /// <summary>Called whenever something happened after which nobody may be at work any more.</summary>
    private async void RestartByItself()
    {
        if (parts.Updates.ReadyVersion is null)
        {
            return;
        }

        // What is happening just now comes to its end first, and a key that was pressed gets where it belongs.
        await Dispatcher.Yield();
        if (MayRestartByItself && TryRestart(staysBehind: !parts.IsInFront(this)))
        {
            await LeaveForGoodAsync();
        }
    }

    private bool TryRestart(bool staysBehind) => isRestarting = parts.Updates.TryRestart(staysBehind);
}
