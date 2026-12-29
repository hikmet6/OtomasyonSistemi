using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Distribution;

/// <summary>The rules of a distribution list (T2-09, K7) that need no database.</summary>
internal static class DistributionListRules
{
    public const int CodeLength = 20;

    public static string CodeFor(long number) => string.Create(CultureInfo.InvariantCulture, $"DL-{number:D6}");

    /// <summary>
    /// The list id of a form's key: the first 16 bytes of SHA-256("distribution-list:" + company + ":" + key), so the same form sent
    /// again finds the same list.
    /// </summary>
    public static Guid IdFor(Guid companyId, string key) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"distribution-list:{companyId:D}:{key}")).AsSpan(0, 16));

    /// <summary>
    /// Whether something of an order happened while the list was open: after it was made and no later than it was closed. The edges
    /// touch without a gap or an overlap, so of two lists of one order, one after the other, a slip belongs to one.
    /// </summary>
    public static bool IsWithin(DateTimeOffset at, DateTimeOffset createdAt, DateTimeOffset? closedAt) => at > createdAt && !IsAfter(at, closedAt);

    /// <summary>Whether something happened after the list was closed, and so changes nothing of how it looks.</summary>
    public static bool IsAfter(DateTimeOffset at, DateTimeOffset? closedAt) => at > closedAt;

    /// <summary>
    /// What became of an order: by the products the list has, whatever else was delivered with them. A cancelled one of which
    /// something was delivered says what was delivered.
    /// </summary>
    public static DistributionState StateOf(IEnumerable<(decimal Quantity, decimal Delivered)> goods, bool isCancelled)
    {
        var (all, any) = (true, false);
        foreach (var (quantity, delivered) in goods)
        {
            all &= delivered >= quantity;
            any |= delivered > 0;
        }

        return all ? DistributionState.Delivered
            : any ? DistributionState.Partly
            : isCancelled ? DistributionState.Cancelled
            : DistributionState.NotDelivered;
    }
}
