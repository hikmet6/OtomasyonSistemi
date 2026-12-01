using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Identity.Persistence;

/// <summary>
/// What one user may do at one location. The location lives in the Organization module, so
/// <see cref="BranchId"/> is checked against its directory when written, not by a foreign key.
/// </summary>
internal sealed class UserBranchAccess : IAuditable
{
    public Guid UserId { get; set; }

    public Guid BranchId { get; set; }

    public BranchAccessLevel Level { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}
