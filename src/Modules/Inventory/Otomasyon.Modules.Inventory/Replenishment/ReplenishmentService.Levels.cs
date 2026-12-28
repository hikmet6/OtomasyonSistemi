using Microsoft.AspNetCore.Http;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;

namespace Otomasyon.Modules.Inventory.Replenishment;

internal sealed partial class ReplenishmentService
{
    public const string BelowKind = "below";

    public const string AboveKind = "above";

    public const string NoAccessMessage = "Bu lokasyonun stoğuna erişiminiz yok.";

    private const int DefaultTake = 50;

    private const int MaxTake = 200;

    /// <summary>
    /// Min Altı / Maks Üstü (K9): the cards below their min, or above their max, at one location or at every location the caller
    /// may see, by location code and internal code, with how many there are of both kinds.
    /// </summary>
    public async Task<(MinMaxList? Value, OperationProblem? Problem)> LevelsAsync(
        Guid? branchId, string? kind, string? q, int? skip, int? take, CancellationToken cancellationToken)
    {
        if (skip < 0)
        {
            return (null, OperationProblem.Invalid("skip", "Atlanacak satır sayısı eksi olamaz."));
        }

        return take is < 1 or > MaxTake
            ? (null, OperationProblem.Invalid("take", $"Bir sayfada 1 ile {MaxTake} arası satır istenebilir."))
            : await ReadLevelsAsync(branchId, kind, q, skip ?? 0, take ?? DefaultTake, cancellationToken);
    }

    /// <summary>
    /// The report in one piece, for its file: the whole of it is worked out for any page, so it is not read page by page. One row
    /// more than a file holds is enough to refuse it.
    /// </summary>
    public Task<(MinMaxList? Value, OperationProblem? Problem)> EveryLevelAsync(Guid? branchId, string? kind, string? q, CancellationToken cancellationToken) =>
        ReadLevelsAsync(branchId, kind, q, 0, ExcelLimits.MaxRows + 1, cancellationToken);

    private async Task<(MinMaxList? Value, OperationProblem? Problem)> ReadLevelsAsync(
        Guid? branchId, string? kind, string? q, int skip, int take, CancellationToken cancellationToken)
    {
        var wanted = string.IsNullOrWhiteSpace(kind) ? BelowKind : kind.Trim().ToLowerInvariant();
        if (wanted is not (BelowKind or AboveKind))
        {
            return (null, OperationProblem.Invalid("kind", $"Tür {BelowKind} ya da {AboveKind} olmalı."));
        }

        if (CheckText(q) is { } shortText)
        {
            return (null, shortText);
        }

        var visible = (await access.ListAsync(cancellationToken)).Select(e => e.BranchId).ToList();
        if (branchId is { } only)
        {
            if (!visible.Contains(only))
            {
                return (null, new OperationProblem(StatusCodes.Status403Forbidden, NoAccessMessage));
            }

            visible = [only];
        }

        var holdings = await snapshot.ReadAsync(() => HoldingsAsync(visible, q, cancellationToken), cancellationToken);
        var above = holdings.Where(h => h.IsAboveMax).ToList();
        var below = holdings.Where(h => h.IsBelowMin).ToList();

        // A passive card is not bought or sent again, so it is not short of anything; what is left of it may still be too much.
        var shown = wanted == AboveKind ? above.Concat(below) : below;
        var cards = await catalog.FindManyAsync([.. shown.Select(h => h.Level.ProductId).Distinct()], cancellationToken);
        below.RemoveAll(h => cards.GetValueOrDefault(h.Level.ProductId) is not { IsActive: true });

        var codes = (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);
        var page = (wanted == AboveKind ? above : below)
            .Select(h => (Holding: h, Card: cards[h.Level.ProductId], BranchCode: codes.GetValueOrDefault(h.Level.BranchId, string.Empty)))
            .OrderBy(x => x.BranchCode, StringComparer.Ordinal)
            .ThenBy(x => x.Card.InternalCode, StringComparer.Ordinal)
            .Skip(skip)
            .Take(take)
            .ToList();
        var units = await catalog.GetUnitNamesAsync([.. page.Select(x => x.Card.BaseUnitId).Distinct()], cancellationToken);
        var brands = await catalog.GetBrandNamesAsync([.. page.Select(x => x.Card.BrandId).Distinct()], cancellationToken);
        return (new MinMaxList(
            wanted == AboveKind ? above.Count : below.Count,
            [.. page.Select(x => Row(x.Holding, x.Card, x.BranchCode))],
            below.Count,
            above.Count), null);

        MinMaxRow Row(LocationHolding holding, ProductInfo card, string branchCode) => new(
            holding.Level.BranchId,
            branchCode,
            card.Id,
            card.InternalCode,
            card.Designation,
            brands.GetValueOrDefault(card.BrandId, string.Empty),
            units.GetValueOrDefault(card.BaseUnitId, string.Empty),
            card.IsActive,
            holding.Available,
            holding.OnTheWay,
            holding.Requested,
            holding.OnHand,
            holding.Level.Min,
            holding.Level.Max,
            wanted == AboveKind ? holding.OnHand - holding.Level.Max!.Value : holding.Level.Min!.Value - holding.OnHand);
    }
}
