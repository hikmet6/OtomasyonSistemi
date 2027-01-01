using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Crm.Quotes;

/// <summary>What of a quote may go into an order, and the order made of it, without the database.</summary>
internal static class QuoteOrderRules
{
    public const string SameCardMessage = "Aynı kart iki satırda farklı fiyatla seçildi; ayrı siparişlere çevirin.";
    public const string TieFirstMessage = "Serbest satırı önce bir stok kartına bağlayın.";

    /// <summary>The rows of the lines chosen, in their order, or the first one that may not be taken.</summary>
    /// <param name="lines">Of the valid revision.</param>
    /// <param name="open">Per main line (<see cref="QuoteOpenQuantities"/>).</param>
    /// <param name="chosen">What the form sent.</param>
    public static (List<QuoteOrderLine>? Taken, CrmProblem? Problem) Take(
        IReadOnlyCollection<QuoteLine> lines, IReadOnlyDictionary<Guid, decimal> open, IReadOnlyList<OrderQuoteLine>? chosen)
    {
        if (chosen is not { Count: > 0 })
        {
            return (null, new("lines", "En az bir satır seçin."));
        }

        if (chosen.Any(c => c is null))
        {
            return (null, new("lines", "Boş satır gönderilemez."));
        }

        var known = lines.ToDictionary(l => l.Id);
        var groups = new HashSet<Guid>();
        var taken = new List<QuoteOrderLine>();
        for (var i = 0; i < chosen.Count; i++)
        {
            (List<QuoteOrderLine>?, CrmProblem?) Wrong(string field, string message) => (null, new(QuoteRules.Line(i, field), message));

            var (lineId, quantity) = chosen[i];
            if (!known.TryGetValue(lineId, out var line))
            {
                return Wrong("lineId", "Bu satır teklifin geçerli revizyonunda yok.");
            }

            var group = line.MainLineId ?? line.Id;
            if (!groups.Add(group))
            {
                return Wrong("lineId", "Bir kalemden ana satır ya da tek bir alternatif seçilir.");
            }

            if (StockQuantityRules.Check(quantity) is { } wrongQuantity)
            {
                return Wrong("quantity", wrongQuantity);
            }

            if (quantity > open[group])
            {
                return Wrong("quantity", open[group] == 0m
                    ? "Bu kalemin açık miktarı kalmadı."
                    : $"Bu kalemden en çok {MovementTexts.Number(open[group])} sipariş edilebilir.");
            }

            if ((line.ProductId ?? line.OrderProductId) is not { } product)
            {
                return Wrong("productId", TieFirstMessage);
            }

            if (line.NetPrice is not { } price)
            {
                return Wrong("lineId", "Fiyatı olmayan satır siparişe çevrilemez.");
            }

            // An order keeps one row and one price per product.
            if (taken.Any(t => t.ProductId == product && (t.UnitId, t.UnitPrice, t.Currency) != (line.UnitId, price, line.Currency)))
            {
                return Wrong("lineId", SameCardMessage);
            }

            taken.Add(new QuoteOrderLine
            {
                LineNo = i + 1, LineId = lineId, ProductId = product, UnitId = line.UnitId, Quantity = quantity, UnitPrice = price, Currency = line.Currency,
            });
        }

        return (taken, null);
    }

    /// <summary>
    /// The order's form, only from what is stored, so that it is the same however often it is sent. Its key is stored with the order:
    /// how it is made may never change. No rate: the one that counts is of the day of the invoice.
    /// </summary>
    public static NewCustomerOrder FormOf(QuoteOrder order, IEnumerable<QuoteOrderLine> lines, Guid partyId) => new(
        $"quote-order:{order.Id:N}", order.BranchId, partyId,
        [.. lines.OrderBy(l => l.LineNo).Select(l => new OperationLine(l.ProductId, l.Quantity, l.UnitId, UnitPrice: l.UnitPrice, Currency: l.Currency))],
        order.DeliveryDate, order.Priority, order.Note, AcceptsCandidate: true);

    /// <summary>Teklif TK-000001 / R2, and what was written.</summary>
    public static string NoteOf(string code, int revisionNo, string? note) =>
        string.Create(CultureInfo.InvariantCulture, $"Teklif {code} / R{revisionNo}") + (note is null ? null : $" – {note}");

    /// <summary>The digest of the form without its key and version. It is stored: what goes in may never change.</summary>
    public static byte[] HashOf(OrderQuoteRequest request)
    {
        var text = new StringBuilder("quote-order");
        QuoteRules.Add(text, request.BranchId, request.DeliveryDate, request.Urgent, request.Note, request.Lines?.Count ?? 0);
        foreach (var line in request.Lines ?? [])
        {
            QuoteRules.Add(text, line?.LineId, line?.Quantity);
        }

        return SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));
    }
}
