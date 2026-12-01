namespace Otomasyon.Modules.Identity.Contracts;

/// <param name="WorkNetworkOnly">
/// "Yalnızca işyeri ağından": the user may sign in only from an allowed IP range of some location; with
/// no such range, or an unknown client address, the sign-in is refused.
/// </param>
public sealed record CreateUserRequest(
    string UserName,
    string FullName,
    string Password,
    string? Email = null,
    string? PhoneNumber = null,
    IReadOnlyList<Guid>? RoleIds = null,
    bool WorkNetworkOnly = false);

/// <summary>Changes the user card; <see cref="WorkNetworkOnly"/> is set to the value given, so send the current one to keep it.</summary>
public sealed record UpdateUserRequest(string FullName, string? Email, string? PhoneNumber, bool WorkNetworkOnly = false);

public sealed record ResetPasswordRequest(string NewPassword);

public sealed record SetUserStatusRequest(bool IsActive);

/// <summary>A user as administrators see it in the user list; never carries password data.</summary>
public sealed record UserSummary(
    Guid Id,
    string UserName,
    string FullName,
    string? Email,
    string? PhoneNumber,
    bool IsActive,
    DateTimeOffset CreatedAt,
    Guid? CreatedBy,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBy,
    IReadOnlyList<RoleReference> Roles,
    bool WorkNetworkOnly = false);

/// <summary>A role by id and name, as shown on a user.</summary>
public sealed record RoleReference(Guid Id, string Name);
