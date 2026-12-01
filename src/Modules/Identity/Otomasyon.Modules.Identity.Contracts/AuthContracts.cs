namespace Otomasyon.Modules.Identity.Contracts;

public sealed record LoginRequest(string UserName, string Password);

/// <summary>
/// The signed-in user as the client sees it; never carries password data. <see cref="Permissions"/>
/// are the user's effective permissions on the channel the request came from.
/// </summary>
public sealed record CurrentUserResponse(
    Guid Id, string UserName, string FullName, IReadOnlyList<string> Roles, IReadOnlyList<string> Permissions);
