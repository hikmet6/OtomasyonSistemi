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

        return Hash(text);
    }

    /// <summary>
    /// The stamp of an area's review: it covers what the approver was shown beside the differences as well, the goods in documents
    /// and what moved since the finish, in any order.
    /// </summary>
    public static string Covering(string stamp, IEnumerable<DocumentGoods> inDocuments, IEnumerable<MovedGoods> moved)
    {
        var text = new StringBuilder(stamp).Append('\n');
        var lines = inDocuments.Select(g => $"D{(int)g.State},{(int)g.Document.Kind},{g.Document.Id:N},{g.ProductId:N},{Number(g.Quantity)}")
            .Concat(moved.Select(m => $"M{m.MovementId:N},{m.ProductId:N},{(m.CameIn ? '+' : '-')}"));
        foreach (var line in lines.Order(StringComparer.Ordinal))
        {
            text.Append(line).Append('\n');
        }

        return Hash(text);
    }

    private static string Hash(StringBuilder text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())).AsSpan(0, 16));

    private static string Number(decimal quantity) => quantity.ToString("0.############################", CultureInfo.InvariantCulture);

    private static void Append(StringBuilder text, char side, Dictionary<(Guid ProductId, Guid ConditionId), decimal> totals)
    {
        foreach (var (key, quantity) in totals.Where(t => t.Value != 0).OrderBy(t => t.Key.ProductId).ThenBy(t => t.Key.ConditionId))
        {
            text.Append(side).Append(key.ProductId.ToString("N")).Append(',').Append(key.ConditionId.ToString("N")).Append(',')
                .Append(Number(quantity)).Append('\n');
        }
    }
}
