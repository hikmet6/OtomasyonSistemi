using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Receiving;

internal sealed partial class ReceiptService
{
    private const string LinePrimaryKey = "PK_GoodsReceiptLines";

    /// <summary>A line checked against its card: lot normalized, condition resolved, the price as sent (when kept).</summary>
    private sealed record CheckedLine(
        Guid ProductId, Guid ConditionId, string? LotNo, decimal DocumentQuantity, decimal? CountedSound, decimal? CountedDamaged, Price? Price);

    private sealed record Price(decimal UnitPrice, string Currency, decimal? Rate);

    /// <summary>
    /// Adds or changes one line (K3) while the receipt waits for its control. The client makes the line id: the same body sent
    /// again is the same line; a change needs the version read, or it conflicts (another device changed it). One line per
    /// product, lot and condition; one price per product and lot (a price written for a lot fills its other lines that have
    /// none, a price emptied on purpose empties theirs). Without the cost permission a price sent is ignored: a line keeps
    /// its own price or takes its lot's, and a move into a lot priced otherwise is refused.
    /// </summary>
    public async Task<(ReceiptDetail? Value, OperationProblem? Problem)> SaveLineAsync(
        Guid id, Guid lineId, SaveReceiptLineRequest request, CancellationToken cancellationToken)
    {
        if (lineId == Guid.Empty)
        {
            return (null, OperationProblem.Invalid("lineId", ReceiptRules.LineIdMessage));
        }

        var (receipt, problem) = await OperableAsync(id, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        var mayCost = await operations.MayAsync(InventoryPermissions.CostView);
        var (line, invalid) = await CheckLineAsync(request, mayCost, cancellationToken);
        if (invalid is not null)
        {
            return (null, invalid);
        }

        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            if (!await HoldAwaitingAsync(receipt!.Id, cancellationToken))
            {
                return (null, NotAwaiting);
            }

            var stored = await db.GoodsReceiptLines.AsNoTracking().SingleOrDefaultAsync(l => l.Id == lineId, cancellationToken);
            if (stored is not null && stored.ReceiptId != id)
            {
                return (null, new OperationProblem(StatusCodes.Status409Conflict, ReceiptRules.LineChangedMessage, "lineId"));
            }

            if (stored is not null && stored.ProductId != line!.ProductId)
            {
                return (null, OperationProblem.Invalid("productId", ReceiptRules.LineProductMessage));
            }

            var others = await db.GoodsReceiptLines.AsNoTracking()
                .Where(l => l.ReceiptId == id && l.Id != lineId && l.ProductId == line!.ProductId)
                .Select(l => new { l.LineNo, l.LotNo, l.ConditionId, l.UnitPrice, l.Currency, l.Rate })
                .ToListAsync(cancellationToken);
            if (others.FirstOrDefault(o => o.LotNo == line!.LotNo && o.ConditionId == line.ConditionId) is { } twin)
            {
                return (null, OperationProblem.Invalid("productId", ReceiptRules.DuplicateLineMessage(twin.LineNo)));
            }

            var lotPrice = others.Where(o => o.LotNo == line!.LotNo && o.UnitPrice is not null)
                .Select(o => new Price(o.UnitPrice!.Value, o.Currency!, o.Rate)).FirstOrDefault();

            // Emptied on purpose, by who may write it. In another lot than it was read in, the line only leaves its own price.
            var cleared = mayCost && request.ClearPrice && line!.Price is null && stored?.UnitPrice is not null;
            var empties = cleared && stored!.LotNo == line!.LotNo;
            Price? price;
            if (mayCost && line!.Price is { } sent)
            {
                if (lotPrice is not null && lotPrice != sent)
                {
                    return (null, OperationProblem.Invalid("unitPrice", ReceiptRules.OtherPriceMessage));
                }

                price = sent;
            }
            else
            {
                // No price sent (or no permission to send one): a line keeps its own price, or takes its lot's. A line moved
                // into a lot priced otherwise is refused: one batch price per product and lot holds on every save (K3).
                var kept = !cleared && stored is { UnitPrice: { } own } ? new Price(own, stored.Currency!, stored.Rate) : null;
                if (kept is not null && lotPrice is not null && kept != lotPrice)
                {
                    return (null, OperationProblem.Invalid("lotNo", ReceiptRules.OnePriceMessage));
                }

                price = kept ?? (empties ? null : lotPrice);
            }

            var now = clock.GetUtcNow();
            if (stored is null)
            {
                var count = await db.GoodsReceiptLines.CountAsync(l => l.ReceiptId == id, cancellationToken);
                if (count >= ReceiptLimits.MaxLines)
                {
                    return (null, OperationProblem.Invalid("lineId", ReceiptRules.LinesFullMessage));
                }

                var lineNo = count == 0 ? 1 : await db.GoodsReceiptLines.Where(l => l.ReceiptId == id).MaxAsync(l => l.LineNo, cancellationToken) + 1;
                db.GoodsReceiptLines.Add(new GoodsReceiptLine
                {
                    Id = lineId,
                    ReceiptId = id,
                    LineNo = lineNo,
                    ProductId = line!.ProductId,
                    ConditionId = line.ConditionId,
                    LotNo = line.LotNo,
                    DocumentQuantity = line.DocumentQuantity,
                    CountedSound = line.CountedSound,
                    CountedDamaged = line.CountedDamaged,
                    UnitPrice = price?.UnitPrice,
                    Currency = price?.Currency,
                    Rate = price?.Rate,
                });
                try
                {
                    await db.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateException exception) when (ApiProblems.IsUniqueViolation(exception, LinePrimaryKey))
                {
                    // The same line id in another receipt, written meanwhile.
                    return (null, new OperationProblem(StatusCodes.Status409Conflict, ReceiptRules.LineChangedMessage, "lineId"));
                }
            }
            else if (!Same(stored, line!, price))
            {
                if (ReceiptRules.ParseVersion(request.Version) is not { } version || !version.AsSpan().SequenceEqual(stored.RowVersion))
                {
                    return (null, new OperationProblem(StatusCodes.Status409Conflict, ReceiptRules.LineChangedMessage, "version"));
                }

                decimal? newPrice = price?.UnitPrice;
                var newCurrency = price?.Currency;
                var newRate = price?.Rate;
                var changed = await db.GoodsReceiptLines.Where(l => l.Id == lineId && l.RowVersion == version).ExecuteUpdateAsync(
                    set => set
                        .SetProperty(l => l.ConditionId, line!.ConditionId)
                        .SetProperty(l => l.LotNo, line!.LotNo)
                        .SetProperty(l => l.DocumentQuantity, line!.DocumentQuantity)
                        .SetProperty(l => l.CountedSound, line!.CountedSound)
                        .SetProperty(l => l.CountedDamaged, line!.CountedDamaged)
                        .SetProperty(l => l.UnitPrice, newPrice)
                        .SetProperty(l => l.Currency, newCurrency)
                        .SetProperty(l => l.Rate, newRate)
                        .SetProperty(l => l.UpdatedAt, now)
                        .SetProperty(l => l.UpdatedBy, user.UserId),
                    cancellationToken);
                if (changed == 0)
                {
                    return (null, new OperationProblem(StatusCodes.Status409Conflict, ReceiptRules.LineChangedMessage, "version"));
                }
            }

            // The line's price fills the lot's other lines that have none: one batch price per product and lot.
            var fills = price is not null && others.Any(o => o.LotNo == line!.LotNo && o.UnitPrice is null);
            if (fills && price is { } written)
            {
                await db.GoodsReceiptLines
                    .Where(l => l.ReceiptId == id && l.Id != lineId && l.ProductId == line!.ProductId && l.LotNo == line.LotNo && l.UnitPrice == null)
                    .ExecuteUpdateAsync(
                        set => set
                            .SetProperty(l => l.UnitPrice, written.UnitPrice)
                            .SetProperty(l => l.Currency, written.Currency)
                            .SetProperty(l => l.Rate, written.Rate)
                            .SetProperty(l => l.UpdatedAt, now)
                            .SetProperty(l => l.UpdatedBy, user.UserId),
                        cancellationToken);
            }

            // An emptied price empties the lot's other lines too, or they would still carry the one price of the lot.
            if (empties)
            {
                await db.GoodsReceiptLines
                    .Where(l => l.ReceiptId == id && l.Id != lineId && l.ProductId == line!.ProductId && l.LotNo == line.LotNo && l.UnitPrice != null)
                    .ExecuteUpdateAsync(
                        set => set
                            .SetProperty(l => l.UnitPrice, (decimal?)null)
                            .SetProperty(l => l.Currency, (string?)null)
                            .SetProperty(l => l.Rate, (decimal?)null)
                            .SetProperty(l => l.UpdatedAt, now)
                            .SetProperty(l => l.UpdatedBy, user.UserId),
                        cancellationToken);
            }

            // The same line sent again changes nothing: the receipt's version stays, so another device's control still goes
            // through (review T2-01 engine M-6); leaving the transaction uncommitted rolls the hold back.
            if (stored is null || !Same(stored, line!, price) || fills)
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }

        return (await DetailOfAsync(id, cancellationToken), null);
    }

    /// <summary>
    /// Removes a line while the receipt waits for its control; a line already gone is answered the same. Also answers the
    /// removed line's card, whose Kontrolde changes (K15).
    /// </summary>
    public async Task<(ReceiptDetail? Value, OperationProblem? Problem, Guid? ProductId)> DeleteLineAsync(Guid id, Guid lineId, CancellationToken cancellationToken)
    {
        var (receipt, problem) = await OperableAsync(id, cancellationToken);
        if (problem is not null)
        {
            return (null, problem, null);
        }

        Guid? productId;

        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            if (!await HoldAwaitingAsync(receipt!.Id, cancellationToken))
            {
                return (null, NotAwaiting, null);
            }

            productId = await db.GoodsReceiptLines.Where(l => l.Id == lineId && l.ReceiptId == id).Select(l => (Guid?)l.ProductId).FirstOrDefaultAsync(cancellationToken);
            await db.GoodsReceiptLines.Where(l => l.Id == lineId && l.ReceiptId == id).ExecuteDeleteAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return (await DetailOfAsync(id, cancellationToken), null, productId);
    }

    /// <summary>The card (exists, active, not serial-tracked), the quantities in base units, the lot, the condition and the price.</summary>
    private async Task<(CheckedLine? Value, OperationProblem? Problem)> CheckLineAsync(
        SaveReceiptLineRequest request, bool mayCost, CancellationToken cancellationToken)
    {
        if (await catalog.FindAsync(request.ProductId, cancellationToken) is not { } product)
        {
            return (null, new OperationProblem(StatusCodes.Status404NotFound, "Stok kartı bulunamadı.", "productId"));
        }

        if (product.TrackingType == TrackingType.Serial)
        {
            return (null, OperationProblem.Invalid("productId", StockPosting.SerialMessage));
        }

        if (!product.IsActive)
        {
            return (null, OperationProblem.Invalid("productId", StockPosting.PassiveCardMessage));
        }

        foreach (var (field, quantity) in new[]
        {
            ("documentQuantity", (decimal?)request.DocumentQuantity), ("countedSound", request.CountedSound), ("countedDamaged", request.CountedDamaged),
        })
        {
            if (quantity is { } value && ReceiptRules.CheckQuantity(value, product.BaseUnitAllowsFraction) is { } message)
            {
                return (null, OperationProblem.Invalid(field, message));
            }
        }

        var lot = BatchFingerprint.NormalizeLot(request.LotNo);
        if (lot?.Length > MovementRules.LotLength)
        {
            return (null, OperationProblem.Invalid("lotNo", $"Lot numarası en çok {MovementRules.LotLength} karakter olabilir."));
        }

        if (lot is not null && !product.AllowsLotNumber && product.TrackingType != TrackingType.Lot)
        {
            return (null, OperationProblem.Invalid("lotNo", ReceiptRules.LotNotAllowedMessage));
        }

        var conditions = (await db.StorageConditions.AsNoTracking().ToListAsync(cancellationToken)).Select(StorageConditionWriter.ToInfo).ToList();
        var condition = StorageConditionRules.ForEntry(product.TracksStorageCondition, request.ConditionId, conditions);
        if (condition.Problem is { } conditionProblem)
        {
            return (null, OperationProblem.Invalid("conditionId", conditionProblem));
        }

        Price? price = null;
        if (mayCost && request.UnitPrice is { } unitPrice)
        {
            if (CurrencyRules.Check(unitPrice, request.Currency, request.Rate) is { } priceProblem)
            {
                return (null, OperationProblem.Invalid(priceProblem));
            }

            price = new Price(unitPrice, CurrencyRules.Normalize(request.Currency), request.Rate);
        }

        return (new CheckedLine(product.Id, condition.Id!.Value, lot, request.DocumentQuantity, request.CountedSound, request.CountedDamaged, price), null);
    }

    private static bool Same(GoodsReceiptLine stored, CheckedLine line, Price? price) =>
        stored.ConditionId == line.ConditionId && stored.LotNo == line.LotNo && stored.DocumentQuantity == line.DocumentQuantity
        && stored.CountedSound == line.CountedSound && stored.CountedDamaged == line.CountedDamaged
        && stored.UnitPrice == price?.UnitPrice && stored.Currency == price?.Currency && stored.Rate == price?.Rate;
}
