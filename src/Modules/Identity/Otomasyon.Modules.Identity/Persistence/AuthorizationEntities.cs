using Microsoft.AspNetCore.Identity;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Identity.Persistence;

internal sealed class AppRole : IdentityRole<Guid>, IAuditable
{
    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }

    public AppRole()
    {
    }

    public AppRole(string name) : base(name)
    {
    }
}

/// <summary>A user's membership in a role; remembers who granted it and when.</summary>
internal sealed class AppUserRole : IdentityUserRole<Guid>, IAuditable
{
    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>A catalog entry as synced from the code-defined <see cref="PermissionDefinition"/>s.</summary>
internal sealed class Permission
{
    public string Key { get; set; } = string.Empty;

    public string Module { get; set; } = string.Empty;

    public string Feature { get; set; } = string.Empty;

    public string Action { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;
}

internal sealed class RolePermission : IAuditable
{
    public Guid RoleId { get; set; }

    public string PermissionKey { get; set; } = string.Empty;

    public Channels Channels { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>A permission given to (Grant) or taken from (Deny) one user, outside their roles.</summary>
internal sealed class UserPermission : IAuditable
{
    public Guid UserId { get; set; }

    public string PermissionKey { get; set; } = string.Empty;

    public UserPermissionEffect Effect { get; set; }

    public Channels Channels { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}
