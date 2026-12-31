using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>
/// What of the slips a list or an export asks for; <see cref="Source"/> is "order", "counter" or empty for both. <see cref="MissingRate"/>:
/// only those with a foreign price without an exchange rate, for a user who may see prices.
/// </summary>
internal sealed record DeliveryNoteFilter(
    Guid? BranchId = null, Guid? PartyId = null, Guid? OrderId = null, string? Source = null, string? Q = null, DateOnly? From = null, DateOnly? To = null,
    bool MissingRate = false);

/// <summary>
/// Teslim Fişleri (T2-04, K13, K14): the slips at the locations the caller may see. A slip is only written with its movement
/// (<see cref="DeliveryNoteWriter"/>); here it is read, with its lines from the ledger and whether it was undone from the
/// movement's reversal.
/// </summary>
internal sealed class DeliveryNoteService(
    InventoryDbContext db,
    IProductCatalog catalog,
    IPartyDirectory parties,
    IBranchDirectory branches,
    IUserDirectory users,
    BinAccess access,
    StockOperations operations,
    ICompanyDirectory company,
    SalePriceService salePrices)
{
    public const int DefaultTake = 50;

    public const int MaxTake = 200;

    public const string NotFoundMessage = "Teslim fişi bulunamadı.";

    public const string NoAccessMessage = "Bu lokasyonun teslim fişlerini görme yetkiniz yok.";

    public const string NoPriceMessage = "Kuru girilmemiş fişleri süzmek için satış fiyatını görme yetkisi gerekir.";

    public async Task<(DeliveryNoteList? Value, OperationProblem? Problem)> ListAsync(
        DeliveryNoteFilter filter, int? skip, int? take, CancellationToken cancellationToken)
    {
        if (FormRules.CheckPage(skip, take, MaxTake) is { } wrongPage)
        {
            return (null, wrongPage);
        }

        var (query, problem) = await FilteredAsync(filter, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        var total = await query!.CountAsync(cancellationToken);
        var page = await query!
            .OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Code)
            .Skip(skip ?? 0).Take(take ?? DefaultTake)
            .ToListAsync(cancellationToken);
        return (new DeliveryNoteList(total, await ItemsAsync(page, cancellationToken)), null);
    }

    /// <summary>A page of the slips with their products, for the file; the price only with the price permission.</summary>
    public async Task<(IReadOnlyList<(DeliveryNoteItem Note, IReadOnlyList<DeliveryNoteLine> Lines)>? Value, OperationProblem? Problem)> WithLinesAsync(
        DeliveryNoteFilter filter, int skip, int take, CancellationToken cancellationToken)
    {
        var (page, problem) = await ListAsync(filter, skip, take, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        var lines = await LinesAsync([.. page!.Items.Select(n => n.MovementId)], cancellationToken);
        return ([.. page.Items.Select(n => (n, (IReadOnlyList<DeliveryNoteLine>)(lines.GetValueOrDefault(n.MovementId) ?? [])))], null);
    }

    /// <summary>A slip with its products; 403 at a location the caller may not see. The price only with the price permission.</summary>
    public async Task<(DeliveryNoteDetail? Value, OperationProblem? Problem)> DetailAsync(Guid id, CancellationToken cancellationToken)
    {
        var note = await db.DeliveryNotes.AsNoTracking().SingleOrDefaultAsync(n => n.Id == id, cancellationToken);
        if (note is null)
        {
            return (null, new OperationProblem(StatusCodes.Status404NotFound, NotFoundMessage));
        }

        if (!await access.CanViewAsync(note.BranchId, cancellationToken))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, NoAccessMessage));
        }

        var header = (await ItemsAsync([note], cancellationToken))[0];
        var cancelledAt = await db.StockMovements.AsNoTracking()
            .Where(m => m.ReversesMovementId == note.MovementId).Select(m => (DateTimeOffset?)m.CreatedAt).SingleOrDefaultAsync(cancellationToken);
        var branch = await branches.FindAsync(note.BranchId, cancellationToken);
        var lines = (await LinesAsync([note.MovementId], cancellationToken)).GetValueOrDefault(note.MovementId) ?? [];
        if (await operations.MayAsync(InventoryPermissions.PriceView)
            && (await salePrices.StatesAsync(note.MovementId, cancellationToken)).Value is { } states)
        {
            var byProduct = states.ToDictionary(s => s.ProductId);
            lines = [.. lines.Select(l => byProduct.GetValueOrDefault(l.ProductId) is { } state ? l with { CanWritePrice = state.CanWrite, IsPriceCorrected = state.IsCorrected, CanWriteRate = l.CanWriteRate && state.CanWrite } : l)];
        }

        return (new DeliveryNoteDetail(header, branch?.Name ?? header.BranchCode, cancelledAt, lines)
        {
            CompanyName = await company.GetCompanyNameAsync(cancellationToken),
        }, null);
    }

    /// <summary>The slips of an order, the newest first; none for a caller who may not see slips.</summary>
    public async Task<IReadOnlyList<DeliveryNoteItem>> OfOrderAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var notes = await db.DeliveryNotes.AsNoTracking().Where(n => n.OrderId == orderId)
            .OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Code).ToListAsync(cancellationToken);
        return notes.Count > 0 && await operations.MayAsync(DeliveryNotePermissions.View) ? await ItemsAsync(notes, cancellationToken) : [];
    }

    /// <summary>The checked filter over the slips the caller may see.</summary>
    private async Task<(IQueryable<DeliveryNote>? Query, OperationProblem? Problem)> FilteredAsync(DeliveryNoteFilter filter, CancellationToken cancellationToken)
    {
        var source = string.IsNullOrWhiteSpace(filter.Source) ? null : filter.Source.Trim().ToLowerInvariant();
        if (source is not (null or "order" or "counter"))
        {
            return (null, OperationProblem.Invalid("source", "Tür order ya da counter olmalı."));
        }

        if (IstanbulDate.CheckRange(filter.From, filter.To) is { } wrongDays)
        {
            return (null, wrongDays);
        }

        var visible = (await access.ListAsync(cancellationToken)).Select(e => e.BranchId).ToList();
        if (filter.BranchId is { } only && !visible.Contains(only))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, NoAccessMessage));
        }

        var query = db.DeliveryNotes.AsNoTracking().Where(n => visible.Contains(n.BranchId));
        if (filter.MissingRate)
        {
            if (!await operations.MayAsync(InventoryPermissions.PriceView))
            {
                return (null, new OperationProblem(StatusCodes.Status403Forbidden, NoPriceMessage));
            }

            var lacking = db.LackingRate();
            query = query.Where(n => lacking.Any(x => x.MovementId == n.MovementId));
        }

        if (filter.BranchId is { } branch)
        {
            query = query.Where(n => n.BranchId == branch);
        }

        if (filter.PartyId is { } party)
        {
            query = query.Where(n => n.PartyId == party);
        }

        if (filter.OrderId is { } order)
        {
            query = query.Where(n => n.OrderId == order);
        }

        if (source is not null)
        {
            var ofOrder = source == "order";
            query = query.Where(n => (n.OrderId != null) == ofOrder);
        }

        if (filter.From is { } from)
        {
            var start = IstanbulDate.StartOf(from);
            query = query.Where(n => n.CreatedAt >= start);
        }

        if (filter.To is { } to)
        {
            var end = IstanbulDate.StartOf(to.AddDays(1));
            query = query.Where(n => n.CreatedAt < end);
        }

        if (!string.IsNullOrWhiteSpace(filter.Q))
        {
            var text = filter.Q.Trim();
            var code = text.ToUpperInvariant();
            query = query.Where(n => n.Code.Contains(code) || n.ReceivedBy!.Contains(text)
                || db.CustomerOrders.Any(o => o.Id == n.OrderId && o.Code.Contains(code)));
        }

        return (query, null);
    }

    /// <summary>The list rows of these slips; a fixed number of queries for any count.</summary>
    private async Task<List<DeliveryNoteItem>> ItemsAsync(IReadOnlyList<DeliveryNote> notes, CancellationToken cancellationToken)
    {
        if (notes.Count == 0)
        {
            return [];
        }

        var movementIds = notes.Select(n => n.MovementId).ToList();
        var reversed = (await db.StockMovements.AsNoTracking()
            .Where(m => m.ReversesMovementId != null && movementIds.Contains(m.ReversesMovementId.Value))
            .Select(m => m.ReversesMovementId!.Value).ToListAsync(cancellationToken)).ToHashSet();
        var lacking = (await LackingRateAsync(movementIds, cancellationToken)).Select(x => x.MovementId).ToHashSet();
        var products = await db.StockMovementLines.AsNoTracking().Where(l => movementIds.Contains(l.MovementId))
            .GroupBy(l => l.MovementId)
            .Select(g => new { g.Key, Count = g.Select(l => l.ProductId).Distinct().Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        var orderIds = notes.Select(n => n.OrderId).OfType<Guid>().Distinct().ToList();
        var orders = orderIds.Count == 0
            ? []
            : await db.CustomerOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Code, cancellationToken);
        var partyNames = await parties.FindManyAsync([.. notes.Select(n => n.PartyId).Distinct()], cancellationToken);
        var branchCodes = (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);
        var names = await users.FindManyAsync([.. notes.Select(n => n.CreatedBy).OfType<Guid>().Distinct()], cancellationToken);
        return [.. notes.Select(n =>
        {
            var party = partyNames.GetValueOrDefault(n.PartyId);
            return new DeliveryNoteItem(
                n.Id, n.Code, n.BranchId, branchCodes.GetValueOrDefault(n.BranchId) ?? string.Empty,
                n.PartyId, party?.Code ?? string.Empty, party?.Name ?? string.Empty,
                n.OrderId, n.OrderId is { } orderId ? orders.GetValueOrDefault(orderId) : null,
                n.MovementId, n.ReceivedBy, n.CreatedAt, n.CreatedBy is { } by ? names.GetValueOrDefault(by)?.FullName : null,
                reversed.Contains(n.MovementId), products.GetValueOrDefault(n.MovementId))
            {
                LacksRate = lacking.Contains(n.MovementId),
            };
        })];
    }

    /// <summary>What of these movements lacks an exchange rate; nothing for a caller who may not see prices.</summary>
    private async Task<HashSet<LackedRate>> LackingRateAsync(IReadOnlyCollection<Guid> movementIds, CancellationToken cancellationToken) =>
        await operations.MayAsync(InventoryPermissions.PriceView)
            ? [.. await db.LackingRate().Where(x => movementIds.Contains(x.MovementId)).Distinct().ToListAsync(cancellationToken)]
            : [];

    /// <summary>What these movements gave out, per product in the order written, with the price that stands when the caller may see prices.</summary>
    private async Task<Dictionary<Guid, List<DeliveryNoteLine>>> LinesAsync(IReadOnlyCollection<Guid> movementIds, CancellationToken cancellationToken)
    {
        var rows = await db.StockMovementLines.AsNoTracking().Where(l => movementIds.Contains(l.MovementId))
            .OrderBy(l => l.LineNo)
            .Select(l => new { l.MovementId, l.ProductId, l.Quantity, l.EnteredUnitId, l.EnteredQuantity })
            .ToListAsync(cancellationToken);
        var productIds = rows.Select(r => r.ProductId).Distinct().ToList();
        var products = await catalog.FindManyAsync(productIds, cancellationToken);
        var brands = await catalog.GetBrandNamesAsync([.. products.Values.Select(p => p.BrandId).Distinct()], cancellationToken);
        var units = await catalog.GetUnitNamesAsync(
            [.. products.Values.Select(p => p.BaseUnitId).Concat(rows.Select(r => r.EnteredUnitId).OfType<Guid>()).Distinct()], cancellationToken);
        var factors = rows.Any(r => r.EnteredUnitId is not null)
            ? await catalog.GetUnitFactorsAsync(productIds, cancellationToken)
            : new Dictionary<Guid, IReadOnlyDictionary<Guid, decimal>>();
        var prices = await operations.MayAsync(InventoryPermissions.PriceView)
            ? await SalePriceReader.ReadAsync(db, catalog, movementIds, cancellationToken)
            : null;
        var lacking = await LackingRateAsync(movementIds, cancellationToken);

        return rows.GroupBy(r => r.MovementId).ToDictionary(m => m.Key, m => m
            .GroupBy(r => r.ProductId)
            .Where(g => products.ContainsKey(g.Key))
            .Select(g =>
            {
                var product = products[g.Key];
                var quantity = g.Sum(r => r.Quantity);

                // A box is written on the slip when all of the product was entered in boxes.
                var entered = g.Select(r => r.EnteredUnitId).Distinct().ToList() is [{ } one] && one != product.BaseUnitId ? one : (Guid?)null;
                var inUnit = entered is not { } unitId ? null
                    : g.All(r => r.EnteredQuantity is > 0m) ? g.Sum(r => r.EnteredQuantity)
                    : factors.GetValueOrDefault(g.Key)?.GetValueOrDefault(unitId) is { } factor and > 0m ? Math.Round(quantity / factor, 3)
                    : (decimal?)null;
                var line = new DeliveryNoteLine(
                    g.Key, product.InternalCode, product.Designation, product.Name, brands.GetValueOrDefault(product.BrandId) ?? string.Empty,
                    quantity, units.GetValueOrDefault(product.BaseUnitId) ?? string.Empty,
                    inUnit, inUnit is null ? null : units.GetValueOrDefault(entered!.Value));
                if (prices?.Of(m.Key, g.Key) is not { } price)
                {
                    return line;
                }

                return line with
                {
                    UnitPrice = price.Current.UnitPrice,
                    Currency = price.Current.UnitPrice is null ? null : price.Current.Currency,
                    Rate = price.Current.Rate,
                    HasMixedPrices = price.IsMixed,
                    PriceSequence = price.Current.Sequence,
                    LacksRate = lacking.Contains(new LackedRate { MovementId = m.Key, ProductId = g.Key }),
                    CanWriteRate = price.Current.UnitPrice is { } each && CurrencyRules.Normalize(price.Current.Currency) != CurrencyRules.Default
                        && SalePriceService.KeepsAmount(price, each),
                };
            })
            .ToList());
    }
}
