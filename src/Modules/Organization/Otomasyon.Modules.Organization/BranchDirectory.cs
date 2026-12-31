using System.Net;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Organization.Persistence;

namespace Otomasyon.Modules.Organization;

internal sealed class BranchDirectory(OrganizationDbContext db) : IBranchDirectory, ICompanyDirectory
{
    public async Task<IReadOnlyList<BranchInfo>> ListAsync(CancellationToken cancellationToken = default) =>
        [.. (await db.Branches.AsNoTracking().OrderBy(b => b.Code).ToListAsync(cancellationToken)).Select(ToInfo)];

    public async Task<BranchInfo?> FindAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var branch = await db.Branches.AsNoTracking().SingleOrDefaultAsync(b => b.Id == id, cancellationToken);
        return branch is null ? null : ToInfo(branch);
    }

    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.Branches.AnyAsync(b => b.Id == id, cancellationToken);

    public async Task<bool> IsInAnyAllowedNetworkAsync(IPAddress? address, CancellationToken cancellationToken = default)
    {
        // The server's own address is no visitor's: the proxy did not say who asks.
        if (address is null || IPAddress.IsLoopback(address))
        {
            return false;
        }

        var stored = await db.Branches.AsNoTracking().Select(b => b.AllowedIpRanges).ToListAsync(cancellationToken);
        return stored.SelectMany(ranges => ranges).Any(text => IpRange.TryParse(text, out var range) && range.Contains(address));
    }

    public async Task<Guid> GetCompanyIdAsync(CancellationToken cancellationToken = default) =>
        await db.Companies.AsNoTracking().Select(c => c.Id).SingleAsync(cancellationToken);

    public async Task<string> GetCompanyNameAsync(CancellationToken cancellationToken = default) =>
        await db.Companies.AsNoTracking().Select(c => c.Name).SingleAsync(cancellationToken);

    internal static BranchInfo ToInfo(Branch branch) =>
        new(branch.Id, branch.Code, branch.Name, branch.Type, [.. branch.AllowedIpRanges], branch.HasReservedArea, branch.RowVersion);
}
