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
/// <paramref name="DefaultRoles"/> names the starting roles (see <see cref="StartingRoles"/>) that get the
/// permission on every channel the first time the permission appears in the catalog; later changes to
/// the roles are never overwritten.
/// </summary>
public sealed record PermissionDefinition(
    string Key, string Module, string Feature, string Action, string Description, IReadOnlyList<string>? DefaultRoles = null);

/// <summary>The roles every installation starts with (the administrator role is kept apart: it holds every permission).</summary>
public static class StartingRoles
{
    public const string Administrator = "Yönetici";
    public const string BranchManager = "Şube Sorumlusu";
    public const string Sales = "Satış Personeli";
    public const string Warehouse = "Depo Personeli";

    /// <summary>Every starting role except the administrator.</summary>
    public static readonly IReadOnlyList<string> NonAdministrators = [BranchManager, Sales, Warehouse];
}

/// <summary>Permission keys owned by the Identity module.</summary>
public static class IdentityPermissions
{
    public const string Login = "System.Session.Login";
    public const string UsersView = "Identity.Users.View";
    public const string UsersManage = "Identity.Users.Manage";
    public const string RolesManage = "Identity.Roles.Manage";
    public const string DevicesView = "Identity.Devices.View";
    public const string DevicesManage = "Identity.Devices.Manage";
}

/// <summary>Builds the authorization policy name for a permission key: <c>.RequireAuthorization(PermissionPolicy.For(key))</c>.</summary>
public static class PermissionPolicy
{
    public const string Prefix = "permission:";

    public static string For(string permissionKey) => Prefix + permissionKey;
}

/// <summary>
/// The channel the current request comes from, for a given user (ADR 0004): the kind of the approved
/// device the request names, or <see cref="Channels.None"/> when the device is unknown, not approved
/// or not open to that user. None holds no permission, the login permission included.
/// </summary>
public interface IRequestChannel
{
    Task<Channels> ForUserAsync(Guid userId, CancellationToken cancellationToken = default);
}

public sealed record PermissionGrant(string Key, Channels Channels);

public sealed record RoleSummary(Guid Id, string Name, IReadOnlyList<PermissionGrant> Permissions);

/// <summary>
/// Replaces the role's permissions. <see cref="Opened"/> is what the role held when the screen read it; when it holds something
/// else by now, the save is refused with 409.
/// </summary>
public sealed record SetRolePermissionsRequest(IReadOnlyList<PermissionGrant> Permissions, IReadOnlyList<PermissionGrant>? Opened = null);

public sealed record CreateRoleRequest(string Name);

/// <summary>
/// Replaces the user's roles. <see cref="Opened"/> are the roles the user had when the screen read them; when they are others by
/// now, the save is refused with 409.
/// </summary>
public sealed record SetUserRolesRequest(IReadOnlyList<Guid> RoleIds, IReadOnlyList<Guid>? Opened = null);

/// <summary>Whether a personal permission adds to (Grant) or takes away from (Deny) what the roles give.</summary>
public enum UserPermissionEffect
{
    Grant = 1,
    Deny = 2,
}

public sealed record UserPermissionGrant(string Key, Channels Channels, UserPermissionEffect Effect);

/// <summary>
/// Replaces the user's personal permissions. <see cref="Opened"/> is what the user held personally when the screen read it; when
/// it is something else by now, the save is refused with 409.
/// </summary>
public sealed record SetUserPermissionsRequest(IReadOnlyList<UserPermissionGrant> Permissions, IReadOnlyList<UserPermissionGrant>? Opened = null);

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
