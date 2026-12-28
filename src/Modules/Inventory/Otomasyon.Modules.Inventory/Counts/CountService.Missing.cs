using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Picking;

namespace Otomasyon.Modules.Inventory.Counts;

internal sealed partial class CountService
{
    private static readonly string[] MissStates = ["all", .. Enum.GetNames<ShelfMissState>().Select(n => n.ToLowerInvariant())];

    /// <summary>
    /// Bulunamayanlar (T2-05, K14): every "Bulunamadı" at the locations the caller may see, also those taken back, the latest
    /// first, with the quantities of its moment and what the count that closed the shelf's task found of the same product and
    /// condition (a key a count does not list was 0 on both sides). Days are Istanbul days. A constant number of queries per page.
    /// </summary>
    public async Task<(MissingList? Value, OperationProblem? Problem)> MissingAsync(
        Guid? branchId, DateOnly? from, DateOnly? to, Guid? productId, Guid? binId, string? state, int? skip, int? take, CancellationToken cancellationToken)
    {
        var wanted = string.IsNullOrWhiteSpace(state) ? "all" : state.Trim().ToLowerInvariant();
        if (!MissStates.Contains(wanted))
        {
            return (null, OperationProblem.Invalid("state", $"Durum {string.Join(", ", MissStates)} değerlerinden biri olmalı."));
        }

        if (skip < 0)
        {
            return (null, OperationProblem.Invalid("skip", "Atlanacak satır sayısı eksi olamaz."));
        }

        if (take is < 1 or > MaxTake)
        {
            return (null, OperationProblem.Invalid("take", $"Bir sayfada 1 ile {MaxTake} arası satır istenebilir."));
        }

        if (IstanbulDate.CheckRange(from, to) is { } wrongDays)
        {
            return (null, wrongDays);
        }

        var visible = (await access.ListAsync(cancellationToken)).Select(e => e.BranchId).ToList();
        if (branchId is { } only && !visible.Contains(only))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, CountRules.NoAccessMessage));
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var query =
            from m in db.ShelfMisses.AsNoTracking()
            join t in db.CountTasks.AsNoTracking() on m.TaskId equals t.Id
            where m.CompanyId == companyId && visible.Contains(t.BranchId)
            select new { Miss = m, Task = t };
        if (branchId is { } branch)
        {
            query = query.Where(x => x.Task.BranchId == branch);
        }

        if (binId is { } bin)
        {
            query = query.Where(x => x.Miss.BinId == bin);
        }

        if (productId is { } product)
        {
            query = query.Where(x => x.Miss.ProductId == product);
        }

        if (from is { } first)
        {
            var start = IstanbulDate.StartOf(first);
            query = query.Where(x => x.Miss.CreatedAt >= start);
        }

        if (to is { } last)
        {
            var end = IstanbulDate.StartOf(last.AddDays(1));
            query = query.Where(x => x.Miss.CreatedAt < end);
        }

        query = wanted switch
        {
            "open" => query.Where(x => x.Miss.WithdrawnAt == null && x.Task.ClosedAt == null),
            "counted" => query.Where(x => x.Miss.WithdrawnAt == null && x.Task.CloseKind == CountTaskCloseKind.Counted),
            "binclosed" => query.Where(x => x.Miss.WithdrawnAt == null && x.Task.CloseKind == CountTaskCloseKind.BinClosed),
            "withdrawn" => query.Where(x => x.Miss.WithdrawnAt != null),
            _ => query,
        };

        var lists = db.PickLists.AsNoTracking();
        var total = await query.CountAsync(cancellationToken);
        var page = await query
            .OrderByDescending(x => x.Miss.CreatedAt)
            .ThenByDescending(x => x.Miss.Id)
            .Skip(skip ?? 0)
            .Take(take ?? DefaultTake)
            .Select(x => new
            {
                x.Miss,
                x.Task,
                BinCode = db.Bins.Where(b => b.Id == x.Miss.BinId).Select(b => b.Code).First(),
                ConditionName = db.StorageConditions.Where(s => s.Id == x.Miss.ConditionId).Select(s => s.Name).FirstOrDefault(),
                List = lists.Where(l => l.Id == x.Miss.PickListId).Select(l => new { l.Code, l.SourceDocumentKind, l.SourceDocumentId }).First(),
                CountCode = db.CountSessions.Where(c => c.Id == x.Task.CountId).Select(c => c.Code).FirstOrDefault(),
                Result = db.CountResults
                    .Where(r => r.SessionId == x.Task.CountId && r.ProductId == x.Miss.ProductId && r.ConditionId == x.Miss.ConditionId)
                    .Select(r => new { r.CountedQuantity, r.SystemQuantity }).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        var sources = await PickSources.ReadAsync(db, [.. page.Select(p => new DocumentRef(p.List.SourceDocumentKind, p.List.SourceDocumentId)).Distinct()], cancellationToken);
        var products = await catalog.FindManyAsync([.. page.Select(p => p.Miss.ProductId).Distinct()], cancellationToken);
        var units = await catalog.GetUnitNamesAsync([.. products.Values.Select(p => p.BaseUnitId).Distinct()], cancellationToken);
        var brands = await catalog.GetBrandNamesAsync([.. products.Values.Select(p => p.BrandId).Distinct()], cancellationToken);
        var names = await users.FindManyAsync([.. page.Select(p => p.Miss.CreatedBy).OfType<Guid>().Distinct()], cancellationToken);
        var codes = (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);
        var rows = page.Select(p =>
        {
            var card = products.GetValueOrDefault(p.Miss.ProductId);
            var now = StateOf(p.Miss, p.Task);
            var counted = now == ShelfMissState.Counted;
            return new MissingRow(
                p.Miss.Id,
                p.Miss.CreatedAt,
                codes.GetValueOrDefault(p.Task.BranchId, string.Empty),
                p.BinCode,
                p.Miss.ProductId,
                card?.InternalCode ?? string.Empty,
                card?.Designation ?? string.Empty,
                brands.GetValueOrDefault(card?.BrandId ?? Guid.Empty, string.Empty),
                p.ConditionName ?? string.Empty,
                units.GetValueOrDefault(card?.BaseUnitId ?? Guid.Empty, string.Empty),
                ShelfMissRules.IsShort(p.Miss.PickedQuantity),
                p.Miss.MissingQuantity,
                p.Miss.PickedQuantity,
                p.Miss.SystemQuantity,
                new DocumentRef(p.List.SourceDocumentKind, p.List.SourceDocumentId),
                sources.GetValueOrDefault(new DocumentRef(p.List.SourceDocumentKind, p.List.SourceDocumentId))?.Code ?? string.Empty,
                p.Miss.PickListId,
                p.List.Code,
                p.Miss.CreatedBy is { } by && names.TryGetValue(by, out var name) ? name.FullName : null,
                now,
                counted ? p.Task.CountId : null,
                counted ? p.CountCode : null,
                counted ? p.Result?.CountedQuantity ?? 0 : null,
                counted ? p.Result?.SystemQuantity ?? 0 : null);
        }).ToList();
        return (new MissingList(total, rows), null);
    }

    /// <summary>A mark taken back stays so, whatever became of the task the others kept open.</summary>
    private static ShelfMissState StateOf(ShelfMiss miss, CountTask task) => miss.WithdrawnAt is not null ? ShelfMissState.Withdrawn
        : task.ClosedAt is null ? ShelfMissState.Open
        : task.CloseKind == CountTaskCloseKind.BinClosed ? ShelfMissState.BinClosed
        : ShelfMissState.Counted;
}
