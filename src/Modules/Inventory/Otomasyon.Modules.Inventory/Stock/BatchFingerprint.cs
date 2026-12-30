using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>
/// The identity of a batch (Parti): goods of one product with the same receipt date, lot, supplier, source document and
/// purchase price are one batch, so two entries of the same goods on the same day add up in one balance. Goods from
/// different suppliers never share a batch (owner ruling S3: the supplier must stay traceable).
/// </summary>
internal static class BatchFingerprint
{
    /// <summary>
    /// The cost counts with every decimal it is kept with: per millimetre a kuruş a metre is the fifth. One of at most four
    /// decimals is written as it was when costs had no more, so the batches of that time are still found.
    /// </summary>
    public static byte[] Compute(
        Guid productId, DateOnly receiptDate, string? lotNo, Guid? supplierId, DocumentRef source, decimal? unitCost, string? currency,
        decimal? rate)
    {
        var text = new StringBuilder()
            .Append(productId.ToString("N")).Append('|')
            .Append(receiptDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|')
            .Append(NormalizeLot(lotNo)).Append('|')
            .Append(supplierId?.ToString("N")).Append('|')
            .Append((int)source.Kind).Append(':').Append(source.Id.ToString("N")).Append('|')
            .Append(unitCost is { } cost ? Math.Round(cost, BasePrice.Decimals, MidpointRounding.AwayFromZero).ToString("0.0000####", CultureInfo.InvariantCulture) : "-").Append('|')
            .Append(unitCost is null ? "-" : NormalizeCurrency(currency)).Append('|')
            .Append(rate is { } r ? Math.Round(r, 6, MidpointRounding.AwayFromZero).ToString("0.000000", CultureInfo.InvariantCulture) : "-")
            .ToString();
        return SHA256.HashData(Encoding.UTF8.GetBytes(text));
    }

    /// <summary>
    /// The fingerprint of the next batch of the same goods (2, 3, …) once the batch of <paramref name="fingerprint"/> has had
    /// its price corrected (T2-01, K11): new goods entered at the old price must not disappear under the correction.
    /// Generation 1 is the fingerprint itself.
    /// </summary>
    public static byte[] Generation(byte[] fingerprint, int generation) =>
        generation <= 1 ? fingerprint : SHA256.HashData(Encoding.UTF8.GetBytes(Convert.ToHexString(fingerprint) + "#" + generation.ToString(CultureInfo.InvariantCulture)));

    /// <summary>A lot number as stored: trimmed, in invariant capitals; null when blank.</summary>
    public static string? NormalizeLot(string? lotNo) => string.IsNullOrWhiteSpace(lotNo) ? null : lotNo.Trim().ToUpperInvariant();

    /// <summary>A currency as stored: trimmed capitals, TRY when blank.</summary>
    public static string NormalizeCurrency(string? currency) => string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant();
}
