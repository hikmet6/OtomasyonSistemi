using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>What a price write changed, for the live signal: the card and the location of the sale.</summary>
internal sealed record SalePriceWritten(SalePriceDetail Detail, Guid BranchId);

/// <summary>
/// The price of a written sale or delivery (T2-04, K25, owner answer S29), per movement and product. The ledger never changes;
/// a write adds a correction with the next sequence, and the price that stands is the latest one. The caller must see (read)
/// or operate at (write) the location of the movement.
/// </summary>
internal sealed partial class SalePriceService(
    InventoryDbContext db,
    BinAccess access,
    StockOperations operations,
    IProductCatalog catalog,
    ICurrentUser user,
    IUserDirectory users,
    ICompanyDirectory company,
    TimeProvider clock)
{
    /// <summary>A sale the caller asked about: its movement, the lines of the product and the price that stands.</summary>
    private sealed record Sale(Guid MovementId, Guid ProductId, Guid BranchId, bool Reversed, IReadOnlyList<Line> Lines, SaleProductPrice Price);

    private sealed record Movement(Guid BranchId, bool Reversed);

    private sealed record Line(decimal Quantity, decimal? EnteredQuantity, Guid? EnteredUnitId, decimal? UnitPrice, string? Currency, decimal? Rate);

    public async Task<(SalePriceDetail? Value, OperationProblem? Problem)> ReadAsync(Guid movementId, Guid productId, CancellationToken cancellationToken)
    {
        var (sale, problem) = await FindAsync(movementId, productId, access.CanViewAsync, cancellationToken);
        return problem is not null ? (null, problem) : (await DetailAsync(sale!, cancellationToken), null);
    }

    /// <summary>Per product of the movement whether the caller may write its price now and whether it was written since; the rule of <see cref="WriteAsync"/>.</summary>
    public async Task<(IReadOnlyList<SalePriceState>? Value, OperationProblem? Problem)> StatesAsync(Guid movementId, CancellationToken cancellationToken)
    {
        var (movement, problem) = await MovementAsync(movementId, access.CanViewAsync, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        var writable = !movement!.Reversed && await access.CanOperateAsync(movement.BranchId, cancellationToken);
        var (view, change) = (await operations.MayAsync(InventoryPermissions.PriceView), await operations.MayAsync(InventoryPermissions.PriceChange));
        var prices = await SalePriceReader.ReadAsync(db, catalog, [movementId], cancellationToken);
        return ([.. prices.Select(p => new SalePriceState(
            p.Key.ProductId, writable && SalePriceRules.MayWrite(p.Value.HasPrice, view, change), p.Value.Corrections.Count > 0))], null);
    }

    /// <summary>
    /// Writes the price: (1) never empty, by the currency rules; (2) the sale (404) where the caller operates (403), not
    /// reversed (400); (3) a unit of the card, the price turned into one per base unit; (4) the sequence the caller read must
    /// still stand (409); (5) the permission for an empty or a written price (403); (6) no written rate emptied that the caller
    /// could not see (400); (7) the correction added, the unique
    /// sequence turning a concurrent write of the same sequence into a conflict.
    /// </summary>
    public async Task<(SalePriceWritten? Value, OperationProblem? Problem)> WriteAsync(
        Guid movementId, Guid productId, SetSalePriceRequest request, CancellationToken cancellationToken)
    {
        if (request.UnitPrice is not { } unitPrice)
        {
            return (null, OperationProblem.Invalid("unitPrice", SalePriceRules.RequiredMessage));
        }

        // Only the price that stands may have more decimals than a typed one; whether it is that one is seen below.
        if (CurrencyRules.Check(unitPrice, request.Currency, request.Rate, derived: true) is { } wrong)
        {
            return (null, OperationProblem.Invalid(wrong.Field, wrong.Message));
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note?.Length > SalePriceRules.NoteLength)
        {
            return (null, OperationProblem.Invalid("note", $"Not en çok {SalePriceRules.NoteLength} karakter olabilir."));
        }

        var (sale, problem) = await FindAsync(movementId, productId, access.CanOperateAsync, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        if (sale!.Reversed)
        {
            return (null, OperationProblem.Invalid("movementId", SalePriceRules.ReversedMessage));
        }

        var units = await catalog.GetUnitsAsync(productId, cancellationToken);
        var factor = request.UnitId is { } unitId ? units.FirstOrDefault(u => u.UnitId == unitId)?.Factor : 1m;
        if (factor is not { } perUnit)
        {
            return (null, OperationProblem.Invalid("unitId", "Bu birim stok kartında yok."));
        }

        var current = sale.Price.Current;
        if (current.Sequence != request.Sequence)
        {
            return (null, new OperationProblem(StatusCodes.Status409Conflict, SalePriceRules.StaleMessage, "sequence"));
        }

        if (!await MayWriteAsync(sale.Price))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, SalePriceRules.ChangeForbiddenMessage));
        }

        var basePrice = SalePriceRules.ToBase(unitPrice, perUnit, current.UnitPrice);
        if ((basePrice != current.UnitPrice && !MovementRules.IsPrice(unitPrice, derived: false)) || !MovementRules.IsPrice(basePrice, derived: true))
        {
            return (null, OperationProblem.Invalid("unitPrice", MovementRules.PriceMessage));
        }

        var wanted = new SalePrice(basePrice, CurrencyRules.Normalize(request.Currency), request.Rate, current.Sequence);
        if (current with { Currency = CurrencyRules.Normalize(current.Currency) } == wanted)
        {
            // The price that stands already: answered as if written, without a row that says nothing changed.
            return (new SalePriceWritten(await DetailAsync(sale, cancellationToken), sale.BranchId), null);
        }

        if (SalePriceRules.EmptiedUnseen(current, sale.Price.Rates, wanted) is { } unseen)
        {
            return (null, OperationProblem.Invalid("rate", SalePriceRules.RateNeededMessage(unseen)));
        }

        // Only another rate: the price is not written again, so no amount moves by what a price per base unit rounds away.
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        db.SalePriceCorrections.Add(current.UnitPrice == basePrice && CurrencyRules.Normalize(current.Currency) == wanted.Currency
            ? RateAlone(companyId, movementId, productId, current.Sequence + 1, sale.Price.Rates.Single(r => r.Currency == wanted.Currency), wanted.Rate, note)
            : Correction(companyId, movementId, productId, current, wanted, SplitFactor(sale.Lines, units), note));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (ApiProblems.IsUniqueViolation(exception, SaleModel.PriceSequenceIndex))
        {
            db.ChangeTracker.Clear();
            return (null, new OperationProblem(StatusCodes.Status409Conflict, SalePriceRules.StaleMessage, "sequence"));
        }

        db.ChangeTracker.Clear();
        (sale, problem) = await FindAsync(movementId, productId, access.CanOperateAsync, cancellationToken);
        return problem is not null ? (null, problem) : (new SalePriceWritten(await DetailAsync(sale!, cancellationToken), sale!.BranchId), null);
    }

    /// <summary>The row that puts <paramref name="wanted"/> in the place of <paramref name="current"/>.</summary>
    private SalePriceCorrection Correction(
        Guid companyId, Guid movementId, Guid productId, SalePrice current, SalePrice wanted, decimal? enteredFactor, string? note)
    {
        var had = current.UnitPrice is not null;
        return new SalePriceCorrection
        {
            Id = Guid.CreateVersion7(),
            CompanyId = companyId,
            MovementId = movementId,
            ProductId = productId,
            Sequence = current.Sequence + 1,
            UnitPrice = wanted.UnitPrice!.Value,
            Currency = wanted.Currency!,
            Rate = wanted.Rate,
            PreviousUnitPrice = current.UnitPrice,
            PreviousCurrency = had ? current.Currency ?? CurrencyRules.Default : null,
            PreviousRate = had ? current.Rate : null,
            EnteredFactor = enteredFactor,
            Note = note,
            CreatedAt = clock.GetUtcNow(),
            CreatedBy = user.UserId,
        };
    }

    /// <summary>The row that writes the exchange rate of a currency in the place of <paramref name="standing"/> and no price.</summary>
    private SalePriceCorrection RateAlone(Guid companyId, Guid movementId, Guid productId, int sequence, SaleRate standing, decimal? rate, string? note) => new()
    {
        Id = Guid.CreateVersion7(),
        CompanyId = companyId,
        MovementId = movementId,
        ProductId = productId,
        Sequence = sequence,
        RateOnly = true,
        Currency = standing.Currency,
        Rate = rate,
        PreviousCurrency = standing.Standing.Count == 1 ? standing.Currency : null,
        PreviousRate = standing.Rate,
        Note = note,
        CreatedAt = clock.GetUtcNow(),
        CreatedBy = user.UserId,
    };

    /// <summary>
    /// The unit of the lines the ledger split over balances: they name it but not how many of it, so the reports need its
    /// size. The base unit needs none, and neither do lines that say their entered quantity. Several such units have no one
    /// size: the reports then show the price per base unit (E-6).
    /// </summary>
    private static decimal? SplitFactor(IEnumerable<Line> lines, IReadOnlyList<ProductUnitInfo> units)
    {
        var split = lines.Where(l => l.EnteredUnitId is not null && l.EnteredQuantity is null or 0m)
            .Select(l => l.EnteredUnitId)
            .Distinct()
            .Where(id => !units.Any(u => u.IsBase && u.UnitId == id))
            .ToList();
        return split is [var only] ? units.FirstOrDefault(u => u.UnitId == only)?.Factor : null;
    }

    /// <summary>The sale or the delivery itself, where the caller is <paramref name="allowed"/>.</summary>
    private async Task<(Movement? Movement, OperationProblem? Problem)> MovementAsync(
        Guid movementId, Func<Guid, CancellationToken, Task<bool>> allowed, CancellationToken cancellationToken)
    {
        var movement = await db.StockMovements.AsNoTracking()
            .Where(m => m.Id == movementId)
            .Select(m => new { m.Kind, m.BranchId, Reversed = db.StockMovements.Any(r => r.ReversesMovementId == m.Id) })
            .SingleOrDefaultAsync(cancellationToken);
        if (movement is null)
        {
            return (null, new OperationProblem(StatusCodes.Status404NotFound, SalePriceRules.NotFoundMessage));
        }

        if (movement.BranchId is not { } branchId || !await allowed(branchId, cancellationToken))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, SalePriceRules.NoAccessMessage));
        }

        if (!SalePriceRules.Corrects(movement.Kind))
        {
            return (null, OperationProblem.Invalid("movementId", SalePriceRules.NotASaleMessage));
        }

        return (new Movement(branchId, movement.Reversed), null);
    }

    private async Task<(Sale? Sale, OperationProblem? Problem)> FindAsync(
        Guid movementId, Guid productId, Func<Guid, CancellationToken, Task<bool>> allowed, CancellationToken cancellationToken)
    {
        var (movement, problem) = await MovementAsync(movementId, allowed, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        var lines = await db.StockMovementLines.AsNoTracking()
            .Where(l => l.MovementId == movementId && l.ProductId == productId)
            .OrderBy(l => l.LineNo)
            .Select(l => new Line(l.Quantity, l.EnteredQuantity, l.EnteredUnitId, l.UnitPrice, l.PriceCurrency, l.PriceRate))
            .ToListAsync(cancellationToken);
        if (lines.Count == 0)
        {
            return (null, new OperationProblem(StatusCodes.Status404NotFound, SalePriceRules.NotFoundMessage));
        }

        var prices = await SalePriceReader.ReadAsync(db, catalog, [movementId], cancellationToken);
        return (new Sale(movementId, productId, movement!.BranchId, movement.Reversed, lines, prices.Of(movementId, productId)), null);
    }

    private async Task<bool> MayWriteAsync(SaleProductPrice price) =>
        SalePriceRules.MayWrite(price.HasPrice, await operations.MayAsync(InventoryPermissions.PriceView), await operations.MayAsync(InventoryPermissions.PriceChange));

    private async Task<SalePriceDetail> DetailAsync(Sale sale, CancellationToken cancellationToken)
    {
        var product = await catalog.FindAsync(sale.ProductId, cancellationToken);
        var units = await catalog.GetUnitsAsync(sale.ProductId, cancellationToken);
        var baseUnit = units.FirstOrDefault(u => u.IsBase);
        var unitNames = await catalog.GetUnitNamesAsync([.. sale.Lines.Select(l => l.EnteredUnitId).OfType<Guid>().Distinct()], cancellationToken);
        var names = await users.FindManyAsync([.. sale.Price.Corrections.Select(c => c.CreatedBy).OfType<Guid>().Distinct()], cancellationToken);
        var current = sale.Price.Current;
        return new SalePriceDetail(
            sale.MovementId,
            sale.ProductId,
            product?.InternalCode ?? string.Empty,
            product?.Designation ?? string.Empty,
            sale.Lines.Sum(l => l.Quantity),
            baseUnit?.Name ?? string.Empty,
            current.UnitPrice,
            current.UnitPrice is null ? null : current.Currency ?? CurrencyRules.Default,
            current.Rate,
            current.Sequence,
            !sale.Reversed && await MayWriteAsync(sale.Price) && await access.CanOperateAsync(sale.BranchId, cancellationToken),
            [.. sale.Lines
                .GroupBy(l => (l.UnitPrice, l.Currency, l.Rate, Unit: l.EnteredUnitId ?? baseUnit?.UnitId))
                .Select(g => new SaleWrittenPrice(
                    g.Key.UnitPrice,
                    g.Key.UnitPrice is null ? null : g.Key.Currency ?? CurrencyRules.Default,
                    g.Key.Rate,
                    g.Key.Unit is { } unit ? unitNames.GetValueOrDefault(unit) ?? baseUnit?.Name ?? string.Empty : string.Empty,
                    g.Sum(l => l.Quantity)))],
            [.. sale.Price.Corrections.OrderByDescending(c => c.Sequence).Select(c => new SalePriceChange(
                c.Sequence, c.UnitPrice, c.Currency, c.Rate, c.PreviousUnitPrice, c.PreviousCurrency, c.PreviousRate, c.Note, c.CreatedAt,
                c.CreatedBy is { } by ? names.GetValueOrDefault(by)?.FullName : null)
                {
                    RateOnly = c.RateOnly,
                    HadDifferentRates = !c.RateOnly && c.PreviousCurrency is not null
                        && SalePriceRules.Rates(sale.Price.Written, SalePriceReader.Of(sale.Price.Corrections.Where(before => before.Sequence < c.Sequence)))
                            .Any(r => r.Standing.Count > 1),
                })],
            [.. units.OrderByDescending(u => u.IsBase).ThenBy(u => u.Factor).Select(u => new ProductFormUnit(u.UnitId, u.Name, u.Factor))])
        {
            Rates = [.. sale.Price.Rates.Select(r => new SaleStandingRates(r.Currency, r.Standing))],
        };
    }
}
