using System.Linq.Expressions;
using Microsoft.AspNetCore.Http;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Reporting;

/// <summary>
/// The locations a report may show (K1): the ones <see cref="IBranchAccess"/> lists for the user (Görüntüle or İşlem;
/// the administrator sees every one). <see cref="All"/> says the user sees every location there is, so the query needs
/// no location predicate at all.
/// </summary>
internal sealed record ReportScope(IReadOnlyList<Guid> Branches, bool All)
{
    public bool None => Branches.Count == 0;

    /// <summary>The visible locations as nullable ids, for a view column that may be null.</summary>
    public List<Guid?> Nullable => [.. Branches.Select(b => (Guid?)b)];
}

/// <summary>
/// Location access for the reports (K1), asked of the Identity module once per request; the location codes come from
/// the Organization module the same way. A report filtered to a location the user may not see is refused with 403; an
/// unfiltered one leaves the other locations out without a word; a user with no access gets an empty report.
/// </summary>
internal sealed class ReportAccess(IBranchAccess access, ICurrentUser user, IBranchDirectory branches)
{
    private IReadOnlyList<UserBranchAccessEntry>? entries;

    private IReadOnlyList<BranchInfo>? all;

    public async Task<ReportScope> ScopeAsync(Guid? branchId, CancellationToken cancellationToken, string field = "branchId")
    {
        var visible = (await EntriesAsync(cancellationToken)).Select(e => e.BranchId).ToList();
        if (branchId is { } wanted && !visible.Contains(wanted))
        {
            throw new ReportRefusedException(StatusCodes.Status403Forbidden, ReportRules.NoStockAccessMessage, field);
        }

        var every = await BranchesAsync(cancellationToken);
        return new ReportScope(visible, every.Count > 0 && every.All(b => visible.Contains(b.Id)));
    }

    /// <summary>The locations the user may see, in code order, with whether they may post there.</summary>
    public async Task<IReadOnlyList<ReportBranchInfo>> VisibleAsync(CancellationToken cancellationToken)
    {
        var mine = await EntriesAsync(cancellationToken);
        return [.. (await BranchesAsync(cancellationToken))
            .Where(b => mine.Any(e => e.BranchId == b.Id))
            .Select(b => new ReportBranchInfo(b.Id, b.Code, b.Name, mine.Any(e => e.BranchId == b.Id && e.Level == BranchAccessLevel.Operate)))];
    }

    /// <summary>Whether the user may post at the location (İşlem): the reports show "Geri al" only there.</summary>
    public async Task<bool> CanOperateAsync(Guid branchId, CancellationToken cancellationToken) =>
        (await EntriesAsync(cancellationToken)).Any(e => e.BranchId == branchId && e.Level == BranchAccessLevel.Operate);

    /// <summary>The code of every location, by id.</summary>
    public async Task<IReadOnlyDictionary<Guid, string>> CodesAsync(CancellationToken cancellationToken) =>
        (await BranchesAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);

    /// <summary>Every location, in code order.</summary>
    public async Task<IReadOnlyList<BranchInfo>> BranchesAsync(CancellationToken cancellationToken) =>
        all ??= [.. (await branches.ListAsync(cancellationToken)).OrderBy(b => b.Code, StringComparer.Ordinal)];

    /// <summary>
    /// A location's place in location-code order, as an expression the database evaluates (the codes live in another
    /// module, so the order is handed over as a CASE over the few location ids).
    /// </summary>
    public async Task<Expression<Func<T, int>>> BranchRankAsync<T>(Expression<Func<T, Guid>> branch, CancellationToken cancellationToken)
    {
        var ordered = (await BranchesAsync(cancellationToken)).Select(b => b.Id).ToList();
        Expression body = Expression.Constant(ordered.Count);
        for (var i = ordered.Count - 1; i >= 0; i--)
        {
            body = Expression.Condition(Expression.Equal(branch.Body, Expression.Constant(ordered[i])), Expression.Constant(i), body);
        }

        return Expression.Lambda<Func<T, int>>(body, branch.Parameters);
    }

    private async Task<IReadOnlyList<UserBranchAccessEntry>> EntriesAsync(CancellationToken cancellationToken) =>
        entries ??= user.UserId is { } id ? await access.ListAsync(id, cancellationToken) : [];
}
