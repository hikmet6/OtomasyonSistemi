using Microsoft.AspNetCore.Identity;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Identity.Persistence;

internal sealed class AppUser : IdentityUser<Guid>, IAuditable
{
    public string FullName { get; set; } = string.Empty;

    /// <summary>A passive user cannot sign in; their history stays.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// "Yalnızca işyeri ağından": the user may sign in only from an allowed IP range of some location.
    /// </summary>
    public bool WorkNetworkOnly { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}
