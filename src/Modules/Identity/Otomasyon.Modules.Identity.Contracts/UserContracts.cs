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

/// <summary>
/// Changes the user card. <see cref="WorkNetworkOnly"/>: null leaves the flag as it is, true or false sets it.
/// <see cref="Opened"/> is the card the editor opened; when it reads otherwise by now, the update is refused with 409. The card's
/// own values and not a version of the row: a sign-in, a failed one, a role or a password write that row too.
/// </summary>
public sealed record UpdateUserRequest(string FullName, string? Email, string? PhoneNumber, bool? WorkNetworkOnly = null, UserCard? Opened = null);

/// <summary>What the user card holds: the values its editor changes.</summary>
public sealed record UserCard(string FullName, string? Email, string? PhoneNumber, bool WorkNetworkOnly);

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

/// <summary>
/// What other modules ask about users by id (ADR 0001): the names a list shows ("Sayan", "Onaylayan", issue 12). An
/// unknown id is left out of the answer; an inactive user is still named (the record outlives the account).
/// </summary>
public interface IUserDirectory
{
    Task<IReadOnlyDictionary<Guid, UserReference>> FindManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default);
}
