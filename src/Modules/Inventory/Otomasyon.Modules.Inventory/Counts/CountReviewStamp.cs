using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Otomasyon.Modules.Inventory.Counts;

/// <summary>
/// The fingerprint of what an approver saw (issue 12): the system's and the counted totals per key, in any order. The
/// approval sends it back; the server computes it again and refuses when the shelf's stock or the count changed meanwhile.
/// An area is compared once, when its count is finished, so its stamp names that finish (T2-10, K2).
/// </summary>
internal static class CountReviewStamp
{
    public static string Compute(IEnumerable<CountKeyQuantity> system, IEnumerable<CountKeyQuantity> counted, DateTimeOffset? finishedAt = null)
    {
        var text = new StringBuilder();
        Append(text, 'S', CountDifference.Totals(system));
        Append(text, 'C', CountDifference.Totals(counted));
        if (finishedAt is { } at)
        {
            text.Append('F').Append(at.UtcTicks.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())).AsSpan(0, 16));
    }

    private static void Append(StringBuilder text, char side, Dictionary<(Guid ProductId, Guid ConditionId), decimal> totals)
    {
        foreach (var (key, quantity) in totals.Where(t => t.Value != 0).OrderBy(t => t.Key.ProductId).ThenBy(t => t.Key.ConditionId))
        {
            text.Append(side).Append(key.ProductId.ToString("N")).Append(',').Append(key.ConditionId.ToString("N")).Append(',')
                .Append(quantity.ToString("0.############################", CultureInfo.InvariantCulture)).Append('\n');
        }
    }
}
