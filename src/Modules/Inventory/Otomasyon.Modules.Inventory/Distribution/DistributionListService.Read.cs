using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Distribution;

internal sealed partial class DistributionListService
{
    public const int DefaultTake = 50;

    public const int MaxTake = 200;

    /// <summary>What is asked of the lists; an empty part is not filtered. <see cref="Code"/> is a part of a list's or an order's code.</summary>
    internal sealed record Filter(Guid? BranchId, bool? Open, string? Code, Guid? PartyId, int? Skip, int? Take);

    /// <summary>The lists of the locations the caller may see, a page of them: the open ones first, then the newest.</summary>
    public async Task<(DistributionListPage? Value, OperationProblem? Problem)> ListAsync(Filter filter, CancellationToken cancellationToken)
    {
        if (filter.Skip < 0)
        {
            return (null, OperationProblem.Invalid("skip", "Atlanacak satır sayısı eksi olamaz."));
        }

        if (filter.Take is < 1 or > MaxTake)
        {
            return (null, OperationProblem.Invalid("take", $"Bir sayfada 1 ile {MaxTake} arası satır istenebilir."));
        }

        var visible = (await access.ListAsync(cancellationToken)).Select(e => e.BranchId).ToList();
        if (filter.BranchId is { } only)
        {
            if (!visible.Contains(only))
            {
                return (null, new OperationProblem(StatusCodes.Status403Forbidden, NoAccessMessage));
            }

            visible = [only];
        }

        // Named here: an expression cannot use the context's own names for these tables.
        IQueryable<DistributionListOrder> rows = db.DistributionListOrders;
        var query = db.DistributionLists.AsNoTracking().Where(l => visible.Contains(l.BranchId));
        if (filter.Open is { } open)
        {
            query = query.Where(l => l.ClosedAt == null == open);
        }

        if (!string.IsNullOrWhiteSpace(filter.Code))
        {
            var code = filter.Code.Trim().ToUpperInvariant();
            query = query.Where(l => l.Code.Contains(code)
                || rows.Any(r => r.ListId == l.Id && db.CustomerOrders.Any(o => o.Id == r.OrderId && o.Code.Contains(code))));
        }

        if (filter.PartyId is { } party)
        {
            query = query.Where(l => rows.Any(r => r.ListId == l.Id && db.CustomerOrders.Any(o => o.Id == r.OrderId && o.PartyId == party)));
        }

        var total = await query.CountAsync(cancellationToken);
        var page = await query
            .OrderBy(l => l.ClosedAt == null ? 0 : 1).ThenByDescending(l => l.CreatedAt).ThenByDescending(l => l.Code)
            .Skip(filter.Skip ?? 0).Take(filter.Take ?? DefaultTake)
            .ToListAsync(cancellationToken);
        var progress = await DistributionProgress.ReadAsync(db, page, cancellationToken);
        return (new DistributionListPage(total, await HeadersAsync(page, progress, cancellationToken)), null);
    }

    /// <summary>A list with its orders; 404 without one, 403 at a location the caller may not see.</summary>
    public async Task<DistributionListOutcome> ReadAsync(Guid id, CancellationToken cancellationToken)
    {
        var (list, problem) = await VisibleAsync(id, cancellationToken);
        return problem is not null ? problem : new DistributionListOutcome(await ReadDetailAsync(list!, cancellationToken), null);
    }

    private async Task<(DistributionList? List, OperationProblem? Problem)> VisibleAsync(Guid id, CancellationToken cancellationToken)
    {
        var list = await db.DistributionLists.AsNoTracking().SingleOrDefaultAsync(l => l.Id == id, cancellationToken);
        return list is null ? (null, new OperationProblem(StatusCodes.Status404NotFound, NotFoundMessage))
            : await access.CanViewAsync(list.BranchId, cancellationToken) ? (list, null)
            : (null, new OperationProblem(StatusCodes.Status403Forbidden, NoAccessMessage));
    }

    private async Task<DistributionListDetail> ReadDetailAsync(DistributionList list, CancellationToken cancellationToken)
    {
        var progress = await DistributionProgress.ReadAsync(db, [list], cancellationToken);
        var rows = progress[list.Id];
        var orderIds = rows.Select(r => r.OrderId).ToList();
        var orders = await db.CustomerOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, cancellationToken);
        var held = list.ClosedAt is null ? await OrderPutBack.ReadAsync(db, orders.Values, cancellationToken) : [];
        var products = await catalog.FindManyAsync([.. rows.SelectMany(r => r.Lines).Select(l => l.ProductId).Distinct()], cancellationToken);
        var units = await catalog.GetUnitNamesAsync([.. products.Values.Select(p => p.BaseUnitId).Distinct()], cancellationToken);
        var names = await parties.FindManyAsync([.. orders.Values.Select(o => o.PartyId).Distinct()], cancellationToken);
        var seesSlips = await operations.MayAsync(DeliveryNotePermissions.View);
        var branch = await branches.FindAsync(list.BranchId, cancellationToken);
        var header = (await HeadersAsync([list], progress, cancellationToken))[0];
        return new DistributionListDetail(header, branch?.Name ?? header.BranchCode, [.. rows.Select(row =>
        {
            var order = orders[row.OrderId];
            var party = names.GetValueOrDefault(order.PartyId);
            return new DistributionOrder(
                order.Id, order.Code, order.PartyId, party?.Code ?? string.Empty, party?.Name ?? string.Empty, order.Note, row.State,
                [.. row.Lines
                    .Select(line =>
                    {
                        var product = products.GetValueOrDefault(line.ProductId);
                        var delivered = row.Delivered.GetValueOrDefault(line.ProductId);
                        return new DistributionGoods(
                            line.ProductId, product?.InternalCode ?? string.Empty, product?.Designation ?? string.Empty,
                            product is null ? string.Empty : units.GetValueOrDefault(product.BaseUnitId) ?? string.Empty, line.Quantity, delivered)
                        {
                            Deliverable = Math.Max(0m, Math.Min(line.Quantity - delivered, held.GetValueOrDefault((order.Id, line.ProductId)).Deliverable)),
                        };
                    })
                    .OrderBy(g => g.InternalCode, StringComparer.Ordinal)])
            {
                Slips = seesSlips ? [.. row.Slips.Select(n => new DistributionSlip(n.Id, n.Code, n.CreatedAt))] : [],
            };
        })])
        {
            CompanyName = await company.GetCompanyNameAsync(cancellationToken),
            CanOperate = await access.CanOperateAsync(list.BranchId, cancellationToken),
        };
    }

    private async Task<List<DistributionListItem>> HeadersAsync(
        IReadOnlyList<DistributionList> lists, Dictionary<Guid, IReadOnlyList<ProgressOrder>> progress, CancellationToken cancellationToken)
    {
        var codes = (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);
        var names = await users.FindManyAsync([.. lists.SelectMany(l => new[] { l.CreatedBy, l.ClosedBy }).OfType<Guid>().Distinct()], cancellationToken);
        string? NameOf(Guid? id) => id is { } one ? names.GetValueOrDefault(one)?.FullName : null;
        return [.. lists.Select(l => new DistributionListItem(
            l.Id, l.Code, l.BranchId, codes.GetValueOrDefault(l.BranchId) ?? string.Empty, l.CreatedAt, NameOf(l.CreatedBy), l.ClosedAt, NameOf(l.ClosedBy),
            progress[l.Id].Count, progress[l.Id].Count(o => o.State == DistributionState.Delivered)))];
    }
}
