namespace Otomasyon.Modules.Identity.Contracts;

public sealed record LoginRequest(string UserName, string Password);

/// <summary>
/// The desktop app's sign-in (<c>POST /api/auth/desktop/login</c>). <see cref="DeviceToken"/> is what an earlier answer gave it, also a
/// refusal (<see cref="LoginProblem.DeviceToken"/>); null the first time, which registers the device.
/// </summary>
public sealed record DesktopLoginRequest(string UserName, string Password, string? DeviceToken);

/// <summary>
/// The app is signed in. <see cref="AccessToken"/> goes with every request as <c>Authorization: Bearer</c> and is given this once; it
/// ends with the sign-out or when it was not used for the length of a session. <see cref="DeviceToken"/> is kept for the next sign-in,
/// in place of the one before.
/// </summary>
public sealed record DesktopLoginResponse(string AccessToken, string DeviceToken, CurrentUserResponse User);

/// <summary>
/// The signed-in user as the client sees it; never carries password data. <see cref="Permissions"/>
/// are the user's effective permissions on the channel the request came from.
/// </summary>
public sealed record CurrentUserResponse(
    Guid Id, string UserName, string FullName, IReadOnlyList<string> Roles, IReadOnlyList<string> Permissions);
