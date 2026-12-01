namespace Otomasyon.Web.Ui.Auth;

public enum LoginOutcome
{
    Succeeded,
    InvalidCredentials,
    LockedOut,

    /// <summary>The password is right but this device waits for an administrator's approval.</summary>
    DevicePending,

    /// <summary>The password is right but this device's registration was revoked.</summary>
    DeviceRevoked,

    /// <summary>The device is approved but not open to this user, or the user may not sign in on its channel.</summary>
    NotAllowedOnDevice,
    Failed,
}

/// <summary>
/// Signs the user in and out. The web client talks to the API's cookie endpoints; the future desktop
/// app supplies its own implementation.
/// </summary>
public interface IAuthClient
{
    Task<LoginOutcome> LoginAsync(string userName, string password);

    Task LogoutAsync();
}
