using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Core.Sessions;
using Otomasyon.Desktop.Look;
using Otomasyon.Desktop.Update;
using Otomasyon.Desktop.Windows;
using Otomasyon.Web.Ui.Auth;

namespace Otomasyon.Desktop.SignIn;

/// <summary>
/// The way into a workspace, step by step: who, the password, and what came of it. Made anew each time nobody is at work, and for another server, so what was
/// typed in it goes with it.
/// </summary>
internal sealed partial class SignInView : UserControl
{
    /// <summary>
    /// How long a password is kept for the next try. Whoever typed it may have left since, and the button that tries again leads into their workspace. In
    /// <see cref="ProgramTexts.WaitingForApproval"/> and <see cref="ProgramTexts.PasswordForgotten"/> too.
    /// </summary>
    public static readonly TimeSpan KeptFor = TimeSpan.FromMinutes(5);

    private readonly DesktopCore core;
    private readonly Questions questions;
    private readonly TimeProvider clock;
    private readonly Func<bool> isCapsLockOn;
    private SignInStep step = null!;

    /// <summary>What a card keeps for the next try, and the timer that runs meanwhile.</summary>
    private Attempt? kept;
    private ITimer? keeping;
    private bool hasLeft;

    /// <param name="packaged">The server this copy of the program was made for; null when it was made for any.</param>
    public SignInView(DesktopCore core, Questions questions, TimeProvider clock, Uri? packaged, Func<bool>? isCapsLockOn = null)
    {
        this.core = core;
        this.questions = questions;
        this.clock = clock;
        this.isCapsLockOn = isCapsLockOn ?? (() => Keyboard.IsKeyToggled(Key.CapsLock));
        InitializeComponent();
        ShowServer(packaged);
        SettingsButton.Click += (_, _) => SettingsWanted?.Invoke();
        RestartButton.Click += (_, _) => RestartWanted?.Invoke();
        RestartButton.IsVisibleChanged += (_, _) =>
        {
            // Once, when it can be done; not each percent on the way there.
            if (RestartButton.IsVisible)
            {
                UpdateWords.SayAloud();
            }
        };
        Begin();
    }

    public event Action? SettingsWanted;

    public event Action? AddressWanted;

    public event Action? RestartWanted;

    /// <summary><see cref="IsInUse"/> may have changed.</summary>
    public event Action? UseChanged;

    /// <summary>The workspace is in front already; this is what has to be said in it.</summary>
    public event Action<string>? SaidAfterwards;

    /// <summary>Somebody is signing in.</summary>
    public bool IsInUse => step.IsInUse;

    public void TakeFocus() => step.TakeFocus();

    /// <summary>It is not shown any more, and nothing may hold on to what was typed in it.</summary>
    public void Leave()
    {
        hasLeft = true;
        StopKeeping();
    }

    /// <summary>The computer woke up. Its timers stood still meanwhile and would leave a password there for longer than it was promised.</summary>
    public void BackAgain()
    {
        if (kept is { } attempt)
        {
            Keep(attempt);
        }
    }

    /// <summary>Something went wrong that nobody thought of.</summary>
    public void Say(string text) => step.Say(text);

    /// <summary>Names may have gone from the list, in the settings.</summary>
    public void PeopleChanged()
    {
        if (step is PeopleCard)
        {
            ShowPeople();
        }
    }

    /// <summary>A new version on its way, and the way to it when it is there. Somebody may sign in meanwhile.</summary>
    /// <param name="ready">What is said of a version that is there; null while none is.</param>
    public void ShowUpdate(UpdateStatus status, string? ready)
    {
        var words = ready ?? (status.State == UpdateState.Downloading ? UpdateTexts.For(status) : "");
        Update.Visibility = words.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateWords.Text = words;
        RestartButton.Visibility = ready is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Anybody at the computer can change the server without signing in, and the next password goes there: so whoever types one sees where to.</summary>
    private void ShowServer(Uri? packaged)
    {
        var server = core.Settings.Server;
        Server.Text = ProgramTexts.ServerOf(server?.Authority);
        Server.ToolTip = Server.Text;
        OtherServer.Say(packaged is null || packaged == server ? null : ProgramTexts.NotPackagedServer(packaged.Authority, server?.Authority), NoteKind.Warning);
    }

    private void Begin()
    {
        if (core.Workspaces.Front is { Locked: LockReason.SessionEnded } ended)
        {
            AskPassword(ended.User.UserName).SaySessionEnded();
        }
        else
        {
            ShowPeople();
        }
    }

    private void ShowPeople(string? problem = null)
    {
        var people = Person.Known(core);
        if (people.Count == 0)
        {
            AskPassword(chosen: null);
            return;
        }

        var card = new PeopleCard(people);
        card.Chosen += person => AskPassword(person.Name);
        card.OtherChosen += () => AskPassword(chosen: null);
        card.Left += TakeOff;
        card.Say(problem);
        Show(card);
    }

    private PasswordCard AskPassword(string? chosen)
    {
        var card = new PasswordCard(chosen, canGoBack: Person.Known(core).Count > 0, isCapsLockOn);
        card.Back += () => ShowPeople();
        card.Submitted += (name, password) => SignIn(new Attempt(name, password, core.Settings.Server, clock.GetTimestamp()));
        card.UseChanged += () => UseChanged?.Invoke();
        Show(card);
        return card;
    }

    private async void SignIn(Attempt attempt)
    {
        if (attempt.Server != core.Settings.Server)
        {
            Refuse(attempt, ProgramTexts.ServerChanged);
            return;
        }

        // A tick may be late; the button is not pressed in the meantime.
        if (LeftOf(attempt) <= TimeSpan.Zero)
        {
            Forget(attempt);
            return;
        }

        StopKeeping();
        step.Say(ProgramTexts.Asking, NoteKind.Quiet);
        SignInResult? result = null;
        // Until the answer is there nothing here can be pressed, so nothing is asked twice.
        IsEnabled = false;
        try
        {
            result = await core.Workspaces.SignInAsync(attempt.UserName, attempt.Password);
        }
        finally
        {
            IsEnabled = true;
            step.Say(null);
            // Broken off by a fault: the card stands there as before, and what it keeps has the time it had.
            if (result is null && !hasLeft && step is WaitingCard or NotReachedCard)
            {
                Keep(attempt);
            }
        }

        Follow(attempt, result);
        PassKeyboard();
    }

    private void Follow(Attempt attempt, SignInResult result)
    {
        var notKept = result.ComputerNotKept ? DesktopTexts.ComputerNotKept : null;
        switch (result.Status)
        {
            case SignInStatus.SignedIn when notKept is not null:
                SaidAfterwards?.Invoke(notKept);
                break;
            case SignInStatus.SignedIn:
                break;
            // Another server or the end of the program came first. A card for this answer would be seen by nobody, and keep the password.
            case var _ when hasLeft:
                break;
            case SignInStatus.Refused when result.Refusal == LoginOutcome.DevicePending:
                WaitForApproval(attempt, notKept);
                break;
            case SignInStatus.ServerNotReached or SignInStatus.NoAnswer:
            // For a moment only: whoever has a button that tries again keeps it, and does not type the password anew.
            case SignInStatus.ComputerNotRead when step is WaitingCard or NotReachedCard:
                SayNotReached(attempt, result.Text!);
                break;
            case SignInStatus.NoRoom:
                ShowPeople(Together(result.Text, notKept));
                break;
            default:
                Refuse(attempt, Together(result.Text, notKept));
                break;
        }
    }

    /// <summary>The password is kept as long as this card stands there, but not for ever, and only by it: the next try needs it again.</summary>
    private void WaitForApproval(Attempt attempt, string? notKept)
    {
        if (step is WaitingCard)
        {
            step.Say(Together(LoginTexts.StillWaiting, notKept), NoteKind.Warning);
        }
        else
        {
            var card = new WaitingCard(core.SignIn.ComputerName);
            card.Again += () => SignIn(attempt);
            card.Back += () => ShowPeople();
            card.Say(notKept, NoteKind.Warning);
            Show(card);
        }

        Keep(attempt);
    }

    /// <summary>As with the approval, the password is kept as long as the card stands there.</summary>
    private void SayNotReached(Attempt attempt, string text)
    {
        if (step is WaitingCard)
        {
            // It can be tried again from there.
            step.Say(text, NoteKind.Warning);
        }
        else
        {
            if (step is not NotReachedCard card)
            {
                card = new NotReachedCard();
                card.Again += () => SignIn(attempt);
                card.AddressWanted += () => AddressWanted?.Invoke();
                card.Back += () => ShowPeople();
                Show(card);
            }

            card.SayReason(text);
        }

        Keep(attempt);
    }

    /// <summary>Counted from when it was typed: a try in vain does not say that the same person made it.</summary>
    private void Keep(Attempt attempt)
    {
        StopKeeping();
        var left = LeftOf(attempt);
        if (left > TimeSpan.Zero)
        {
            kept = attempt;
            keeping = clock.CreateTimer(_ => Forget(attempt), null, left, Timeout.InfiniteTimeSpan);
        }
        else
        {
            Forget(attempt);
        }
    }

    private TimeSpan LeftOf(Attempt attempt) => KeptFor - clock.GetElapsedTime(attempt.Typed);

    private void Forget(Attempt attempt) => AskPassword(attempt.UserName).Say(ProgramTexts.PasswordForgotten, NoteKind.Warning);

    private void StopKeeping()
    {
        keeping?.Dispose();
        (kept, keeping) = (null, null);
    }

    private void Refuse(Attempt attempt, string? text)
    {
        // Whoever typed a name still has it in the box.
        if (step is not PasswordCard)
        {
            AskPassword(attempt.UserName);
        }

        step.Say(text);
    }

    /// <summary>Somebody is to go from the list: a name that is only remembered at once, a workspace with more in it than "Ana Sayfa" after a question.</summary>
    private async void TakeOff(Person person)
    {
        if (person.Open is not { } workspace)
        {
            core.Settings.Forget(person.Name);
            ShowPeople();
            return;
        }

        IsEnabled = false;
        try
        {
            var tabs = workspace.Tabs.All.Count;
            if (tabs > 1 && !await questions.AskAsync(new Question(
                ProgramTexts.CloseWorkspaceQuestion, ProgramTexts.WorkspaceIsLost, ProgramTexts.Close, ProgramTexts.Of(person.Name, ProgramTexts.Open(tabs)))))
            {
                return;
            }
        }
        finally
        {
            IsEnabled = true;
            PassKeyboard();
        }

        // Here it is closed at once. The server may take its time, and nobody has to wait for that.
        var signingOut = core.Workspaces.CloseAsync(workspace);
        ShowPeople();
        await signingOut;
    }

    private void Show(SignInStep next)
    {
        StopKeeping();
        step = next;
        Place.Child = next;
        PassKeyboard();
        UseChanged?.Invoke();
    }

    /// <summary>To the step that is shown now. Whoever works in another program meanwhile keeps the keyboard, and the window passes it on when they come back.</summary>
    private void PassKeyboard()
    {
        if (Window.GetWindow(this) is { IsActive: true })
        {
            // A step that came just now is not laid out yet and cannot take the keyboard before.
            UpdateLayout();
            TakeFocus();
        }
    }

    private static string Together(params string?[] sentences) => string.Join(Environment.NewLine, sentences.OfType<string>());
}
