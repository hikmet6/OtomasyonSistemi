using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;

namespace Otomasyon.Modules.Inventory.Counts;

internal sealed partial class CountService
{
    /// <summary>
    /// Sayım Farkları: the keys of approved counts whose counted quantity differs from the system's, at the locations the
    /// caller may see, the latest first. Days are Istanbul days. No price or cost. A constant number of queries per page.
    /// </summary>
    public async Task<(CountDifferenceList? Value, OperationProblem? Problem)> DifferencesAsync(
        Guid? branchId, DateOnly? from, DateOnly? to, Guid? productId, Guid? binId, int? skip, int? take, CancellationToken cancellationToken)
    {
        if (skip < 0)
        {
            return (null, OperationProblem.Invalid("skip", "Atlanacak satır sayısı eksi olamaz."));
        }

        if (take is < 1 or > MaxTake)
        {
            return (null, OperationProblem.Invalid("take", $"Bir sayfada 1 ile {MaxTake} arası satır istenebilir."));
        }

        if (from > to)
        {
            return (null, OperationProblem.Invalid("to", "Bitiş tarihi başlangıçtan önce olamaz."));
        }

        var visible = (await access.ListAsync(cancellationToken)).Select(e => e.BranchId).ToList();
        if (branchId is { } only && !visible.Contains(only))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, CountRules.NoAccessMessage));
        }

        var query =
            from r in db.CountResults.AsNoTracking()
            join c in db.CountSessions.AsNoTracking() on r.SessionId equals c.Id
            where c.Status == CountStatus.Approved && visible.Contains(c.BranchId) && r.CountedQuantity != r.SystemQuantity
            select new { Result = r, Count = c };
        if (branchId is { } branch)
        {
            query = query.Where(x => x.Count.BranchId == branch);
        }

        if (binId is { } bin)
        {
            query = query.Where(x => x.Count.BinId == bin);
        }

        if (productId is { } product)
        {
            query = query.Where(x => x.Result.ProductId == product);
        }

        if (from is { } first)
        {
            var start = IstanbulDate.StartOf(first);
            query = query.Where(x => x.Count.ReviewedAt >= start);
        }

        if (to is { } last)
        {
            var end = IstanbulDate.StartOf(last.AddDays(1));
            query = query.Where(x => x.Count.ReviewedAt < end);
        }

        var total = await query.CountAsync(cancellationToken);
        var page = await query
            .OrderByDescending(x => x.Count.ReviewedAt)
            .ThenBy(x => x.Count.Code)
            .ThenBy(x => x.Result.ProductId)
            .ThenBy(x => x.Result.ConditionId)
            .Skip(skip ?? 0)
            .Take(take ?? DefaultTake)
            .Select(x => new
            {
                x.Count.Id,
                x.Count.Code,
                x.Count.ReviewedAt,
                x.Count.BranchId,
                BinCode = db.Bins.Where(b => b.Id == x.Count.BinId).Select(b => b.Code).FirstOrDefault(),
                x.Result.ProductId,
                ConditionName = db.StorageConditions.Where(s => s.Id == x.Result.ConditionId).Select(s => s.Name).FirstOrDefault(),
                x.Result.SystemQuantity,
                x.Result.CountedQuantity,
                x.Count.ReasonText,
                x.Count.ReviewedBy,
            })
            .ToListAsync(cancellationToken);

        var products = await catalog.FindManyAsync([.. page.Select(p => p.ProductId).Distinct()], cancellationToken);
        var units = await catalog.GetUnitNamesAsync([.. products.Values.Select(p => p.BaseUnitId).Distinct()], cancellationToken);
        var names = await users.FindManyAsync([.. page.Select(p => p.ReviewedBy).OfType<Guid>().Distinct()], cancellationToken);
        var codes = (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);
        var rows = page.Select(p =>
        {
            var card = products.GetValueOrDefault(p.ProductId);
            return new CountDifferenceRow(
                p.Id,
                p.Code,
                p.ReviewedAt ?? default,
                codes.GetValueOrDefault(p.BranchId, string.Empty),
                p.BinCode ?? string.Empty,
                p.ProductId,
                card?.InternalCode ?? string.Empty,
                card?.Designation ?? string.Empty,
                p.ConditionName ?? string.Empty,
                units.GetValueOrDefault(card?.BaseUnitId ?? Guid.Empty, string.Empty),
                p.SystemQuantity,
                p.CountedQuantity,
                p.CountedQuantity - p.SystemQuantity,
                p.ReasonText,
                p.ReviewedBy is { } by && names.TryGetValue(by, out var name) ? name.FullName : null);
        }).ToList();
        return (new CountDifferenceList(total, rows), null);
    }
}
