using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>
/// A digest of a posting request without its idempotency key: the same key sent again with the same body returns the
/// first result, with another body it is a conflict. Every field and the line order count; trailing zeros do not.
/// </summary>
internal static class RequestHash
{
    public static byte[] Compute(PostingRequest request)
    {
        var text = new StringBuilder()
            .Append((int)request.Kind).Append('|')
            .Append(Text(request.Reason)).Append('|')
            .Append(request.PartyId?.ToString("N")).Append('|')
            .Append(Document(request.Document)).Append('|')
            .Append(Text(request.Note)).Append('|')
            .Append(request.Lines.Count);

        // Only a form that says more than its movement keeps adds this, so every other hash stays as it was.
        if (request.Fingerprint is { } fingerprint)
        {
            text.Append("|X:").Append(Text(fingerprint));
        }

        foreach (var line in request.Lines)
        {
            text.Append("\n")
                .Append(line.ProductId.ToString("N")).Append('|')
                .Append(Number(line.Quantity)).Append('|')
                .Append(line.UnitId?.ToString("N")).Append('|');
            if (line.From is { } from)
            {
                text.Append("F:").Append(from.BranchId?.ToString("N")).Append(',').Append(from.BinId?.ToString("N")).Append(',')
                    .Append(from.BatchId?.ToString("N")).Append(',').Append(from.ConditionId?.ToString("N")).Append(',').Append(Document(from.Document));

                // Only a source that names it adds this, so every other hash stays as it was.
                if (!from.BroughtBy.IsNone)
                {
                    text.Append(",S:").Append(Document(from.BroughtBy));
                }
            }

            text.Append('|');
            if (line.To is { } to)
            {
                text.Append("T:").Append(to.BinId.ToString("N")).Append(',').Append(to.ConditionId?.ToString("N")).Append(',').Append(Document(to.Document));
            }

            text.Append('|');
            if (line.Batch is { } batch)
            {
                text.Append("B:").Append(batch.ReceiptDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(',')
                    .Append(Text(batch.LotNo)).Append(',').Append(batch.SupplierId?.ToString("N")).Append(',').Append(Document(batch.SourceDocument));
            }

            text.Append('|');
            if (line.Price is { } price)
            {
                text.Append("P:").Append(Number(price.UnitPrice)).Append(',').Append(Text(price.Currency)).Append(',')
                    .Append(price.Rate is { } rate ? Number(rate) : null);
            }
        }

        return SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));
    }

    /// <summary>A text with its length in front, so no separator inside it can make two requests look alike.</summary>
    private static string Text(string? value) => value is null ? "~" : $"{value.Length}:{value}";

    private static string Document(DocumentRef document) => $"{(int)document.Kind}:{document.Id:N}";

    private static string Number(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
}
