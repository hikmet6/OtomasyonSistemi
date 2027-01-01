namespace Otomasyon.Desktop.Core.Sessions;

/// <summary>
/// Where this computer keeps the token the server knows it by, from one sign-in to the next and for everybody who signs in here (ADR 0034). The
/// program around the core brings it. Each of the three may throw: <see cref="DesktopSignIn"/> says what comes of it.
/// </summary>
public interface IDeviceTokenStore
{
    /// <summary>
    /// Null when there is none, or none that is worth anything. Throws when there is one that cannot be read just now. May take a moment, as writing may.
    /// </summary>
    string? Read();

    void Write(string token);

    void Forget();
}
