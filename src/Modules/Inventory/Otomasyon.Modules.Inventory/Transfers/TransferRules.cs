using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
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
    public static Guid IdFor(Guid companyId, string key) => Hashed($"transfer:{companyId:D}:{key}");

    /// <summary>The id of a report of surplus goods, made from its form's key in the same way.</summary>
    public static Guid SurplusIdFor(Guid companyId, string key) => Hashed($"transfer-surplus:{companyId:D}:{key}");

    private static Guid Hashed(string text) => new(SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan(0, 16));

    public static string CodeFor(long number) => string.Create(CultureInfo.InvariantCulture, $"TR-{number:D6}");

    /// <summary>The number of a dispatch slip (S31).</summary>
    public static string SlipCodeFor(long number) => string.Create(CultureInfo.InvariantCulture, $"SF-{number:D6}");

    /// <summary>
    /// Locks the header for the rest of the transaction (K7) if the transfer is still being prepared; false when it is not. The
    /// update changes nothing: it waits for a cancelling or a departure in progress and then sees what that one wrote.
    /// </summary>
    public static async Task<bool> LockPreparingAsync(InventoryDbContext db, Guid id, CancellationToken cancellationToken) =>
        await db.Transfers
            .Where(t => t.Id == id && t.Status == TransferStatus.Preparing)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.Status, TransferStatus.Preparing), cancellationToken) == 1;
}
