using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Otomasyon.Modules.Inventory.Orders;

/// <summary>
/// The digest of an order form without its key and version (K16): the same key with the same body gets the first result,
/// with another body it is a conflict. Forms that post a movement hash like every posting (<c>Stock.RequestHash</c>).
/// </summary>
internal static class OrderRequestHash
{
    public static byte[] Compute(string operation, Guid orderId, params IEnumerable<object?> parts)
    {
        var text = new StringBuilder(operation).Append('|').Append(orderId.ToString("N"));
        foreach (var part in parts)
        {
            text.Append('|').Append(Text(part));
        }

        return SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));
    }

    // Written with its length in front, so no separator inside a text makes two forms look alike.
    private static string Text(object? part)
    {
        var text = part switch
        {
            null => null,
            string value => value,
            Guid id => id.ToString("N"),
            decimal number => number.ToString("0.############################", CultureInfo.InvariantCulture),
            DateOnly day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Enum value => Convert.ToInt32(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
            _ => throw new ArgumentException($"No text for {part.GetType().Name}.", nameof(part)),
        };
        return text is null ? "~" : $"{text.Length}:{text}";
    }
}
