using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.Windows;

namespace Otomasyon.Desktop;

/// <summary>The end of everything that is open: the window is closed, Windows shuts down, or the program works with another server from now on.</summary>
internal sealed partial class MainWindow
{
    private readonly List<Task> closingViews = [];
    private bool isAsking;

    /// <summary>While the pages are asked; after them the window asks about the others itself.</summary>
    private bool areAskingPages;
    private bool mayClose;
    private bool isClosed;
    private Task? ending;

    /// <summary>Windows shuts down, or the person leaves it: nobody is asked, and it returns when everybody is signed out, or the time for it is over.</summary>
    public void EndNow()
    {
        mayClose = true;
        var end = EndAsync();
        // Answers of the server come back to this thread, so it must not stand still meanwhile.
        var waiting = new DispatcherFrame();
        end.ContinueWith(_ => waiting.Continue = false, TaskScheduler.Default);
        Dispatcher.PushFrame(waiting);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (mayClose)
        {
            parts.SavePlace(this);
            return;
        }

        e.Cancel = true;
        Leave();
    }

    protected override void OnClosed(EventArgs e)
    {
        isClosed = true;
        base.OnClosed(e);
    }

    /// <summary>
    /// Pressed twice it is still one question. It may stand in a tab the person has left since, where they do not see it, and the cross would seem dead:
    /// the second time brings it to the front.
    /// </summary>
    private async void Leave()
    {
        if (ending is not null)
        {
            return;
        }

        if (isAsking)
        {
            BringQuestion();
            return;
        }

        isAsking = true;
        try
        {
            await Dispatcher.Yield();
            CloseOver();
            if (!await MayLeaveAsync(ProgramTexts.LeaveQuestion, ProgramTexts.Close))
            {
                return;
            }
        }
        finally
        {
            isAsking = false;
        }

        try
        {
            await EndAsync();
        }
        finally
        {
            // Whatever went wrong on the way: who wanted to leave is not held back by it.
            mayClose = true;
            if (!isClosed)
            {
                Close();
            }
        }
    }

    private async void UseServer(Uri address)
    {
        if (ending is not null)
        {
            return;
        }

        if (isAsking)
        {
            // The cross was pressed, a page asks, and the person went to the settings instead of answering.
            BringQuestion();
            SayInFront(ProgramTexts.AnswerFirst);
            return;
        }

        isAsking = true;
        try
        {
            if (address != parts.Core.Settings.Server && !await MayLeaveAsync(ProgramTexts.ChangeServerQuestion, ProgramTexts.ChangeServer))
            {
                return;
            }
        }
        finally
        {
            isAsking = false;
        }

        if (ending is not null)
        {
            return;
        }

        isAddressWanted = false;
        var signingOut = parts.Core.UseServerAsync(address);
        Follow();
        await signingOut;
    }

    /// <summary>The pages of the person in front ask themselves. For the others, whom nobody can ask, the person in front is.</summary>
    private async Task<bool> MayLeaveAsync(string title, string yes)
    {
        areAskingPages = true;
        try
        {
            if (!await AskPagesAsync())
            {
                return false;
            }
        }
        finally
        {
            areAskingPages = false;
        }

        var others = Workspaces.LockedWithTabs;
        return others.Count == 0 || await questions.AskAsync(new Question(
            title, ProgramTexts.OthersAreLost, yes,
            [.. others.Select(workspace => ProgramTexts.Of(workspace.User.UserName, ProgramTexts.Open(workspace.Tabs.All.Count)))]));
    }

    /// <summary>The one that a page asks already. Whoever wanted it first waits for the answer.</summary>
    private void BringQuestion()
    {
        if (areAskingPages)
        {
            _ = AskPagesAsync();
        }
    }

    private Task<bool> AskPagesAsync()
    {
        if (WindowState == WindowState.Minimized)
        {
            // Closed from the taskbar: a question in a window nobody sees would wait for ever.
            InFront.Bring(this);
        }

        return Workspaces.MayLeaveAsync();
    }

    private Task EndAsync() => ending ??= SignEverybodyOutAsync();

    private async Task SignEverybodyOutAsync()
    {
        // First let the task of this be known: what follows looks at it.
        await Dispatcher.Yield(DispatcherPriority.Send);
        CloseOver();
        Follow();
        var signingOut = Workspaces.CloseAllAsync();
        try
        {
            await Task.WhenAll([signingOut, .. closingViews]).WaitAsync(Workspaces.LeaveLimit, parts.Clock);
        }
        catch (TimeoutException)
        {
            // Nobody waits longer for a browser that does not end; it goes with the program.
        }
    }

    private async Task CloseAsync(WorkspaceView view)
    {
        // It is told of this while the workspace is still closing.
        await Dispatcher.Yield();
        try
        {
            await view.CloseAsync();
        }
        finally
        {
            Views.Children.Remove(view);
        }
    }
}
