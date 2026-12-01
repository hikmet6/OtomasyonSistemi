namespace Otomasyon.Modules.Identity.Contracts;

/// <summary>The device kinds a permission can be granted for (GLOSSARY: Kanal).</summary>
[Flags]
public enum Channels
{
    None = 0,
    Phone = 1,
    Computer = 2,
    DesktopApp = 4,
    All = Phone | Computer | DesktopApp,
}

/// <summary>
/// One entry of the permission catalog. Each module registers its definitions in DI; the Identity
/// module syncs them to the database at startup, so only keys the code checks can be granted.
/// </summary>
public sealed record PermissionDefinition(string Key, string Module, string Feature, string Action, string Description);

/// <summary>Permission keys owned by the Identity module.</summary>
public static class IdentityPermissions
{
    public const string Login = "System.Session.Login";
    public const string UsersView = "Identity.Users.View";
    public const string UsersManage = "Identity.Users.Manage";
    public const string RolesManage = "Identity.Roles.Manage";
}

/// <summary>Builds the authorization policy name for a permission key: <c>.RequireAuthorization(PermissionPolicy.For(key))</c>.</summary>
public static class PermissionPolicy
{
    public const string Prefix = "permission:";

    public static string For(string permissionKey) => Prefix + permissionKey;
}

/// <summary>The channel the current request comes from.</summary>
public interface IRequestChannel
{
    Channels Current { get; }
}

public sealed record PermissionGrant(string Key, Channels Channels);

public sealed record RoleSummary(Guid Id, string Name, IReadOnlyList<PermissionGrant> Permissions);

public sealed record SetRolePermissionsRequest(IReadOnlyList<PermissionGrant> Permissions);

public sealed record CreateRoleRequest(string Name);

public sealed record SetUserRolesRequest(IReadOnlyList<Guid> RoleIds);

/// <summary>Whether a personal permission adds to (Grant) or takes away from (Deny) what the roles give.</summary>
public enum UserPermissionEffect
{
    Grant = 1,
    Deny = 2,
}

public sealed record UserPermissionGrant(string Key, Channels Channels, UserPermissionEffect Effect);

public sealed record SetUserPermissionsRequest(IReadOnlyList<UserPermissionGrant> Permissions);

public enum PermissionSourceKind
{
    Role = 1,
    UserGrant = 2,
    UserDeny = 3,
}

/// <summary>Where a permission comes from: a role (named) or the user's own grant or deny.</summary>
public sealed record PermissionSource(PermissionSourceKind Kind, string? RoleName = null);

/// <summary>One catalog permission as it ends up for a user on a channel, with where it comes from.</summary>
public sealed record EffectivePermission(string Key, bool Granted, IReadOnlyList<PermissionSource> Sources);
