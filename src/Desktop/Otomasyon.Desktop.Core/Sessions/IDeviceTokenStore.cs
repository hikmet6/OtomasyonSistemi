namespace Otomasyon.Desktop.Core.Sessions;

/// <summary>
/// Where this computer keeps the token each server knows it by, from one sign-in to the next and for everybody who signs in here (ADR 0034). A token is for
/// the server that gave it and for no other: whoever has it is this computer there. The program around the core brings the place. Each of the three may throw: <see cref="DesktopSignIn"/> says what comes of it.
/// </summary>
public interface IDeviceTokenStore
{
    /// <summary>
    /// Null when there is none of this server, or none that is worth anything. Throws when there is one that cannot be read just now. May take a moment, as writing may.
    /// </summary>
    string? Read(Uri server);

    void Write(Uri server, string token);

    /// <summary>Those of all servers.</summary>
    void Forget();
}
