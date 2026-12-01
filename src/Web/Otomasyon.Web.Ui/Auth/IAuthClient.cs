namespace Otomasyon.Web.Ui.Auth;

public enum LoginOutcome
{
    Succeeded,
    InvalidCredentials,
    LockedOut,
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
