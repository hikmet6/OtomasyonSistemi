using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Notifications;

/// <summary>The words of a notification (T2-13, R7): the kind, the document, whose it is or where, how many products. Never a price.</summary>
internal static class NotificationTexts
{
    public const string Done = "Tamamlandı";

    public const string Cancelled = "İptal edildi";

    public const string NotUrgent = "Acil değil";

    /// <summary>A count its approver sent back.</summary>
    public const string Recounting = "Yeniden sayılıyor";

    /// <summary>Free goods an order that is still open does not wait for any more: it has them, or somebody else took them.</summary>
    public const string NotWaiting = "Artık beklemiyor";

    /// <param name="party">The customer, the supplier, the other location or the shelf, by the kind.</param>
    public static string Of(NotificationKind kind, DocumentKind documentKind, bool fetched, string? code, string? party, int products)
    {
        var word = kind switch
        {
            NotificationKind.UrgentOrder => documentKind == DocumentKind.Transfer ? "Acil depo isteği" : "Acil sipariş",
            NotificationKind.IncomingTransfer => "Gelen transfer",
            NotificationKind.ReceiptDiscrepancy => "Mal kabul uyuşmazlığı",
            NotificationKind.CountApproval => "Onay bekleyen sayım",
            NotificationKind.ArrivedGoods => fetched ? "Depodan istenen mal geldi" : "Beklenen mal geldi",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
        return code is null ? word : $"{word}: {string.Join(" · ", new[] { code, party, products > 0 ? $"{products} ürün" : null }.Where(part => !string.IsNullOrEmpty(part)))}";
    }
}
