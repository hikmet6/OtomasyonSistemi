using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory;

/// <summary>The caller's access to a location, asked of the Identity module (Görüntüle / İşlem).</summary>
internal sealed class BinAccess(IBranchAccess access, ICurrentUser user)
{
    private Guid UserId => user.UserId ?? Guid.Empty;

    public Task<bool> CanViewAsync(Guid branchId, CancellationToken cancellationToken) =>
        access.CanViewAsync(UserId, branchId, cancellationToken);

    public Task<bool> CanOperateAsync(Guid branchId, CancellationToken cancellationToken) =>
        access.CanOperateAsync(UserId, branchId, cancellationToken);

    public Task<IReadOnlyList<UserBranchAccessEntry>> ListAsync(CancellationToken cancellationToken) =>
        access.ListAsync(UserId, cancellationToken);
}
