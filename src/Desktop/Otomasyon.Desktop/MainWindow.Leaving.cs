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

    /// <summary>
    /// What is asked now. A lock takes it away at once (<see cref="EndAsking"/>), while the code that waits for the answer learns of it only later: it goes on
    /// only if this is still its own.
    /// </summary>
    private Asking? asking;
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
        Leave(new LeaveWish(ProgramTexts.LeaveQuestion, ProgramTexts.Close, MayEnd: () => true));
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
    private async void Leave(LeaveWish wanted)
    {
        if (ending is not null)
        {
            return;
        }

        if (asking is { } open)
        {
            open.Wish = wanted;
            BringQuestion(open);
            return;
        }

        var own = asking = new Asking { Wish = wanted };
        try
        {
            await Dispatcher.Yield();
            if (asking != own)
            {
                return;
            }

            CloseOver();
            if (!await PagesMayLeaveAsync(own))
            {
                return;
            }

            // What the others are asked about is also what is done.
            wanted = own.Wish;
            if (!await OthersMayLeaveAsync(own, wanted.Title, wanted.Yes))
            {
                return;
            }

            // Their yes takes its way here over this thread, and a lock may have come in between.
            if (asking != own)
            {
                return;
            }
        }
        finally
        {
            Ended(own);
        }

        // Windows may be shutting down by now: then only the end counts.
        if (ending is not null || wanted.MayEnd())
        {
            await LeaveForGoodAsync();
        }
    }

    private async Task LeaveForGoodAsync()
    {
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

        if (asking is { } open)
        {
            // The cross was pressed, a page asks, and the person went to the settings instead of answering.
            BringQuestion(open);
            SayInFront(ProgramTexts.AnswerFirst);
            return;
        }

        var own = asking = new Asking();
        try
        {
            if (address != parts.Core.Settings.Server
                && !(await PagesMayLeaveAsync(own) && await OthersMayLeaveAsync(own, ProgramTexts.ChangeServerQuestion, ProgramTexts.ChangeServer)))
            {
                return;
            }

            // As in Leave.
            if (asking != own)
            {
                return;
            }
        }
        finally
        {
            Ended(own);
        }

        if (ending is not null)
        {
            return;
        }

        isAddressWanted = false;
        var signingOut = parts.Core.UseServerAsync(address);
        Follow();
        // The version of the new one counts from now on.
        parts.Updates.Check();
        await signingOut;
    }

    /// <summary>
    /// The person at work was locked out, and what they were asked or had wanted is over in this moment. What is wanted from now on is a wish of its own.
    /// </summary>
    private void EndAsking()
    {
        if (asking is not null)
        {
            asking = null;
            CloseOver();
        }
    }

    /// <summary>After a lock another one may be there already, which goes on.</summary>
    private void Ended(Asking own)
    {
        if (asking == own)
        {
            asking = null;
        }
    }

    /// <summary>The pages of the person in front ask themselves.</summary>
    private async Task<bool> PagesMayLeaveAsync(Asking own)
    {
        own.IsOfPages = true;
        try
        {
            return await AskPagesAsync() && asking == own;
        }
        finally
        {
            own.IsOfPages = false;
        }
    }

    /// <summary>The others nobody can ask, so the person in front is.</summary>
    private async Task<bool> OthersMayLeaveAsync(Asking own, string title, string yes)
    {
        var others = Workspaces.LockedWithTabs;
        if (others.Count == 0)
        {
            return true;
        }

        var question = new Question(
            title, ProgramTexts.OthersAreLost, yes,
            [.. others.Select(workspace => ProgramTexts.Of(workspace.User.UserName, ProgramTexts.Open(workspace.Tabs.All.Count)))]);
        return await questions.AskAsync(question, () => asking == own) && asking == own;
    }

    /// <summary>The one that a page asks already. Whoever wanted it first waits for the answer.</summary>
    private void BringQuestion(Asking open)
    {
        if (open.IsOfPages)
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

    /// <param name="Title">What is asked when others have something open.</param>
    /// <param name="Yes">The word for it.</param>
    /// <param name="MayEnd">The last word, when nobody has anything against it any more.</param>
    private sealed record LeaveWish(string Title, string Yes, Func<bool> MayEnd);

    /// <summary>One round of questions, from the wish to the last answer.</summary>
    private sealed class Asking
    {
        /// <summary>What the person wanted last: to close the program, or to start it again. They may change their mind while a page still asks.</summary>
        public LeaveWish? Wish { get; set; }

        /// <summary>While the pages are asked; after them the window asks about the others itself.</summary>
        public bool IsOfPages { get; set; }
    }
}
