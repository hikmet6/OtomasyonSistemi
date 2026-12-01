namespace Otomasyon.Modules.Identity.Contracts;

public sealed record CreateUserRequest(
    string UserName,
    string FullName,
    string Password,
    string? Email = null,
    string? PhoneNumber = null,
    IReadOnlyList<Guid>? RoleIds = null);

public sealed record UpdateUserRequest(string FullName, string? Email, string? PhoneNumber);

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
    IReadOnlyList<RoleReference> Roles);

/// <summary>A role by id and name, as shown on a user.</summary>
public sealed record RoleReference(Guid Id, string Name);
