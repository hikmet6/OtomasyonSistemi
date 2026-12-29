using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Counts;

internal sealed partial class CountService
{
    /// <summary>
    /// The open count tasks at the locations the caller may see, the oldest first (T2-05, K11): the shelf, who opened it,
    /// which cards were not found there and the count that runs on it. No quantity: the count is blind.
    /// </summary>
    public async Task<(CountTaskList? Value, OperationProblem? Problem)> TasksAsync(Guid? branchId, int? skip, int? take, CancellationToken cancellationToken)
    {
        if (skip < 0)
        {
            return (null, OperationProblem.Invalid("skip", "Atlanacak satır sayısı eksi olamaz."));
        }

        if (take is < 1 or > MaxTake)
        {
            return (null, OperationProblem.Invalid("take", $"Bir sayfada 1 ile {MaxTake} arası satır istenebilir."));
        }

        var visible = (await access.ListAsync(cancellationToken)).Select(e => e.BranchId).ToList();
        if (branchId is { } only && !visible.Contains(only))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, CountRules.NoAccessMessage));
        }

        var open = OpenTasks(visible, branchId);
        var total = await open.CountAsync(cancellationToken);
        var page = await open
            .OrderBy(t => t.CreatedAt).ThenBy(t => t.Id)
            .Skip(skip ?? 0).Take(take ?? DefaultTake)
            .Select(t => new
            {
                Task = t,
                Bin = db.Bins.Where(b => b.Id == t.BinId).Select(b => new { b.Code, b.Kind }).First(),
                Count = db.CountSessions
                    .Where(c => c.BinId == t.BinId && (c.Status == CountStatus.Counting || c.Status == CountStatus.PendingApproval))
                    .Select(c => new { c.Id, c.Code, c.Status }).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        var ids = page.Select(p => p.Task.Id).ToList();
        var marks = (await db.ShelfMisses.AsNoTracking().Where(m => ids.Contains(m.TaskId) && m.WithdrawnAt == null)
            .OrderBy(m => m.CreatedAt).Select(m => new { m.TaskId, m.ProductId }).ToListAsync(cancellationToken)).ToLookup(m => m.TaskId, m => m.ProductId);
        var products = await catalog.FindManyAsync([.. marks.SelectMany(m => m).Distinct()], cancellationToken);
        var codes = (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);
        var names = await users.FindManyAsync([.. page.Select(p => p.Task.CreatedBy).OfType<Guid>().Distinct()], cancellationToken);
        return (new CountTaskList(total, [.. page.Select(p => new CountTaskItem(
            p.Task.Id,
            p.Task.BranchId,
            codes.GetValueOrDefault(p.Task.BranchId, string.Empty),
            p.Task.BinId,
            p.Bin.Code,
            p.Task.CreatedAt,
            p.Task.CreatedBy is { } by && names.TryGetValue(by, out var name) ? name.FullName : null,
            marks[p.Task.Id].Count(),
            [.. marks[p.Task.Id].Distinct().Select(id => products.GetValueOrDefault(id)?.Designation ?? string.Empty)],
            p.Count?.Id,
            p.Count?.Code,
            p.Count?.Status)
        {
            BinKind = p.Bin.Kind,
        })]), null);
    }

    private IQueryable<CountTask> OpenTasks(List<Guid> visible, Guid? branchId)
    {
        var open = db.CountTasks.AsNoTracking().Where(t => t.ClosedAt == null && visible.Contains(t.BranchId));
        return branchId is { } branch ? open.Where(t => t.BranchId == branch) : open;
    }
}
