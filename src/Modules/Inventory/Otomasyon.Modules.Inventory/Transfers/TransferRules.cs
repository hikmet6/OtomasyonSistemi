using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Transfers;

/// <summary>What the steps of a transfer share (T2-06): its id, its code and the lock on its header.</summary>
internal static class TransferRules
{
    public const int CodeLength = 20;

    /// <summary>
    /// The transfer id of a form's key: the first 16 bytes of SHA-256("transfer:" + company + ":" + key), so the same form sent
    /// again finds the same transfer.
    /// </summary>
    public static Guid IdFor(Guid companyId, string key) => FormRules.IdOf("transfer", companyId, key);

    /// <summary>The id of the transfer "Depodan getir" opens for an order, made from the form's key in the same way (T2-08, K6).</summary>
    public static Guid FetchIdFor(Guid companyId, string key) => FormRules.IdOf("transfer-order", companyId, key);

    /// <summary>The id of a report of surplus goods, made from its form's key in the same way.</summary>
    public static Guid SurplusIdFor(Guid companyId, string key) => FormRules.IdOf("transfer-surplus", companyId, key);

    public static string CodeFor(long number) => string.Create(CultureInfo.InvariantCulture, $"TR-{number:D6}");

    /// <summary>The number of a dispatch slip (S31).</summary>
    public static string SlipCodeFor(long number) => string.Create(CultureInfo.InvariantCulture, $"SF-{number:D6}");

    /// <summary>
    /// What a transfer being prepared still has to pick of a product: what it asks for less what lies in Gidecekler for it. A
    /// pick list plans it, and it is not free for another transfer (T2-07).
    /// </summary>
    public static decimal Unpicked(decimal wanted, decimal inOutgoing) => Math.Max(0m, wanted - inOutgoing);

    /// <summary>Why the order waits again for goods a bound transfer does not bring (T2-08, K13), as its history says it after the transfer's code.</summary>
    public const string WithdrawnWord = "Geri çekildi";

    public const string SenderCancelledWord = "Depo iptal etti";

    public const string NotSentWord = "Gönderilmedi";

    public const string KeptWord = "Gönderende kaldı";

    public const string LostWord = "Kayıp";

    /// <summary>The reasons a bound transfer is cancelled with when its order no longer wants what it was to bring (K7).</summary>
    public const string OrderCancelledReason = "Sipariş iptal edildi";

    public const string OrderLoweredReason = "Sipariş azaltıldı";

    public const string OrderDeliveredReason = "Sipariş teslim edildi";

    /// <summary>The order wants as much as ever and got it another way: from its own shelf or with another transfer.</summary>
    public const string OrderCoveredReason = "Siparişin beklediği mal başka yerden karşılandı";

    public static string ReleasedNote(string code, string why) => $"{code} · {why}";

    /// <summary>A part of a line of "Teslim al": <paramref name="Line"/> is the form's line, <paramref name="Before"/> what an earlier part took of it.</summary>
    public readonly record struct ArrivalPart(int Line, decimal Quantity, bool ForOrder, decimal Before);

    /// <summary>
    /// Splits what arrived with a bound transfer (T2-08, K5), line by line: the order gets of each product what it still
    /// <paramref name="needs"/>, the rest is free. A line may give both parts; one with no quantity to split stays as it is.
    /// </summary>
    public static List<ArrivalPart> SplitArrival(
        IReadOnlyList<(Guid ProductId, decimal Quantity)> lines, IReadOnlyDictionary<Guid, decimal> needs)
    {
        var left = new Dictionary<Guid, decimal>(needs);
        var parts = new List<ArrivalPart>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            var (productId, quantity) = lines[i];
            var given = Math.Max(0m, Math.Min(quantity, left.GetValueOrDefault(productId)));
            if (given > 0)
            {
                left[productId] -= given;
                parts.Add(new ArrivalPart(i, given, ForOrder: true, Before: 0m));
            }

            if (given == 0 || quantity > given)
            {
                parts.Add(new ArrivalPart(i, quantity - given, ForOrder: false, Before: given));
            }
        }

        return parts;
    }

    /// <summary>
    /// Locks the header for the rest of the transaction (K7) if the transfer is still being prepared; false when it is not. The
    /// update changes nothing: it waits for a cancelling or a departure in progress and then sees what that one wrote. The
    /// header of the order a transfer is bound to comes right after it (T2-08, K6), before the pick list.
    /// </summary>
    public static async Task<bool> LockPreparingAsync(InventoryDbContext db, Guid id, CancellationToken cancellationToken)
    {
        if (await db.Transfers
            .Where(t => t.Id == id && t.Status == TransferStatus.Preparing)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.Status, TransferStatus.Preparing), cancellationToken) != 1)
        {
            return false;
        }

        if (await BoundToAsync(db, id, cancellationToken) is { } orderId)
        {
            await AllocationStore.LockOrderAsync(db, orderId, cancellationToken);
        }

        return true;
    }

    /// <summary>The order a transfer is bound to; written once, so it is read without a lock. Null for any other transfer.</summary>
    public static Task<Guid?> BoundToAsync(InventoryDbContext db, Guid id, CancellationToken cancellationToken) =>
        db.Transfers.Where(t => t.Id == id).Select(t => t.OrderId).SingleOrDefaultAsync(cancellationToken);

    /// <summary>The transfer's header locked until the transaction ends, as last committed; null when there is none.</summary>
    public static Task<Transfer?> LockAsync(InventoryDbContext db, Guid id, CancellationToken cancellationToken) =>
        db.Transfers
            .FromSql($"SELECT * FROM inventory.Transfers WITH (UPDLOCK, ROWLOCK) WHERE Id = {id}")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
}
