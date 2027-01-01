using Otomasyon.Web.Ui.Auth;

namespace Otomasyon.Desktop.Core.Sessions;

public enum SignInStatus
{
    SignedIn,

    /// <summary>By the server; <see cref="SignInResult.Refusal"/> says why.</summary>
    Refused,

    ServerNotReached,

    /// <summary>The server was reached and did not answer in time. It may have taken the sign-in all the same.</summary>
    NoAnswer,

    /// <summary>As many people as the computer keeps open are open.</summary>
    NoRoom,

    /// <summary>Another sign-in still waits for its answer.</summary>
    Busy,

    /// <summary>The token of this computer is there and cannot be read just now. The server was not asked.</summary>
    ComputerNotRead,
}

/// <summary>How a sign-in went, and the sentence for the person. No record: it carries the session to the workspace.</summary>
public sealed class SignInResult
{
    private SignInResult(SignInStatus status, string? text)
    {
        Status = status;
        Text = text;
    }

    public SignInStatus Status { get; }

    /// <summary>Why the server refused, and only then; <see cref="LoginOutcome.DevicePending"/> for a computer that waits for its approval.</summary>
    public LoginOutcome? Refusal { get; private init; }

    /// <summary>In Turkish; null for a sign-in that succeeded.</summary>
    public string? Text { get; }

    /// <summary>
    /// The token of this computer could not be written, so the server may take it for a new one next time and let it wait for approval again
    /// (<see cref="DesktopTexts.ComputerNotKept"/>). That comes beside whatever else the answer was.
    /// </summary>
    public bool ComputerNotKept { get; private init; }

    internal DesktopSession? Session { get; private init; }

    internal static SignInResult SignedIn(DesktopSession session, bool computerNotKept) =>
        new(SignInStatus.SignedIn, text: null) { Session = session, ComputerNotKept = computerNotKept };

    internal static SignInResult Refused(LoginOutcome refusal, bool computerNotKept) =>
        new(SignInStatus.Refused, LoginTexts.ForOutcome(refusal)) { Refusal = refusal, ComputerNotKept = computerNotKept };

    internal static SignInResult NotReached(string text) => new(SignInStatus.ServerNotReached, text);

    internal static SignInResult NoAnswer() => new(SignInStatus.NoAnswer, DesktopTexts.NoAnswer);

    internal static SignInResult NoRoom(bool computerNotKept) => new(SignInStatus.NoRoom, DesktopTexts.NoRoom) { ComputerNotKept = computerNotKept };

    internal static SignInResult Busy() => new(SignInStatus.Busy, DesktopTexts.Busy);

    internal static SignInResult ComputerNotRead() => new(SignInStatus.ComputerNotRead, DesktopTexts.ComputerNotRead);
}
