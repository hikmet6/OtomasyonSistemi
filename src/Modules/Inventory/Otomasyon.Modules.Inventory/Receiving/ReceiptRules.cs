using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Receiving;

/// <summary>
/// The goods receipt rules that need no database (T2-01, K1–K3): the receipt's id from the form's key, its code, the
/// quantities of a line (base units, zero allowed, the card's fraction rule) and the messages.
/// </summary>
internal static class ReceiptRules
{
    public const int CodeLength = 20;

    public const string NotFoundMessage = "Mal kabul bulunamadı.";

    public const string NoAccessMessage = "Bu lokasyonun mal kabullerine erişiminiz yok.";

    public const string NoOperateMessage = "Bu lokasyonda mal kabul yetkiniz yok.";

    public const string KeyRequiredMessage = "İşlem anahtarı gerekli.";

    public const string SupplierRequiredMessage = "Tedarikçiyi seçin.";

    public const string SupplierMessage = "Tedarikçi, tedarikçi olarak işaretli, aktif bir cari olmalı.";

    public const string ArrivalAheadMessage = "Geliş tarihi ileri bir tarih olamaz.";

    public const string NotAwaitingMessage = "Mal kabulün kontrolü bitti ya da iptal edildi; satırları değişmez.";

    public const string HeaderNotAwaitingMessage = "Mal kabulün kontrolü bitti ya da iptal edildi; bilgileri artık değişmez.";

    public const string HeaderStaleMessage = "Mal kabul siz düzenlerken başka bir yerde değişti; şimdiki bilgilere bakıp yeniden kaydedin.";

    public const string LineNotFoundMessage = "Mal kabul satırı bulunamadı.";

    public const string LineChangedMessage = "Bu satır başka bir cihazda değişti; ekranı yenileyin.";

    public const string LineProductMessage = "Satırın ürünü değişmez; satırı silip yenisini ekleyin.";

    public const string LineIdMessage = "Satır kimliği gerekli.";

    public const string OnePriceMessage = "Aynı ürün ve lotun satırlarında fiyat aynı olmalı.";

    /// <summary>Another price written on a line of a priced lot: with the way to it.</summary>
    public const string OtherPriceMessage = $"{OnePriceMessage} Değiştirmek için önce fiyatı boşaltıp kaydedin, sonra yenisini yazın.";

    public const string LotNotAllowedMessage = "Bu üründe lot numarası girilmez.";

    public const string ReasonRequiredMessage = "İptal için bir gerekçe seçin.";

    public const string UndoReasonRequiredMessage = "Kararı geri almak için bir gerekçe seçin.";

    public const string NotControlledMessage = "Mal kabulün kontrolü tamamlanmadı ya da mal kabul iptal edildi.";

    public const string DiscrepancyNotFoundMessage = "Uyuşmazlık bulunamadı.";

    public const string DiscrepancyChangedMessage = "Uyuşmazlık siz bakarken değişti; ekranı yenileyin.";

    public const string DecidedMessage = "Bu uyuşmazlık için karar verilmiş; önce kararı geri alın.";

    public const string ShortReturnMessage = "Eksik mal iade edilmez; eksiği onaylayın.";

    public const string NotReturnPendingMessage = "Bu uyuşmazlık iade beklemiyor.";

    public const string NothingToUndoMessage = "Bu uyuşmazlık için geri alınacak bir karar yok.";

    public const string DecisionsFirstMessage = "Önce uyuşmazlık kararlarını geri alın; sonra mal kabulü iptal edin.";

    public const string NoApproveMessage = "Kontrolü bitmiş mal kabulü yalnız sorumlu (Mal Kabul › Onayla) iptal eder.";

    public const string NoLinesMessage = "Kontrol için en az bir satır girin.";

    public const string SupplierPassiveMessage = "Tedarikçi pasife alınmış ya da tedarikçi değil; kontrol tamamlanamaz. Tedarikçiyi değiştirin ya da yeniden aktifleştirin.";

    public const string StaleMessage = "Mal kabul siz bakarken değişti; ekranı yenileyip yeniden deneyin.";

    public static readonly string LinesFullMessage = $"Bir mal kabulde en çok {ReceiptLimits.MaxLines} satır olur.";

    /// <summary>"3. satır sayılmadı: sağlam ve hasarlı miktarını girin (yoksa 0)."</summary>
    public static string NotCountedMessage(int lineNo) =>
        string.Create(CultureInfo.InvariantCulture, $"{lineNo}. satır sayılmadı: sağlam ve hasarlı miktarını girin (yoksa 0).");

    /// <summary>"Bu ürün bu lot ve muhafazayla 3. satırda var."</summary>
    public static string DuplicateLineMessage(int lineNo) =>
        string.Create(CultureInfo.InvariantCulture, $"Bu ürün aynı lot ve muhafazayla {lineNo}. satırda var.");

    /// <summary>
    /// The receipt id of a form's key: the first 16 bytes of SHA-256("receipt:" + company + ":" + key). The same form sent
    /// twice opens one receipt.
    /// </summary>
    public static Guid IdFor(Guid companyId, string key)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"receipt:{companyId:D}:{key}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    public static string CodeFor(long number) => string.Create(CultureInfo.InvariantCulture, $"MK-{number:D6}");

    /// <summary>
    /// Why a quantity of a line is wrong; null when it is fine. Zero is a quantity here (goods not on the document, a line
    /// counted empty); in base units, at most three decimals, whole where the card's unit takes no fraction.
    /// </summary>
    public static string? CheckQuantity(decimal quantity, bool allowsFraction)
    {
        if (quantity < 0)
        {
            return "Miktar sıfır ya da daha büyük olmalı.";
        }

        if (quantity > StockQuantityRules.Max)
        {
            return "Miktar çok büyük.";
        }

        if (!StockQuantityRules.HasAtMostThreeDecimals(quantity))
        {
            return "Miktar en çok üç ondalık olabilir.";
        }

        return !allowsFraction && decimal.Truncate(quantity) != quantity ? StockQuantityRules.WholeMessage : null;
    }

    /// <summary>
    /// A posting line's field (<c>lines[3].quantity</c>) in receipt rows: <paramref name="receiptLineOf"/> gives the receipt
    /// row of each posting line. A field that names no posting line stays as it is; one past them becomes <c>lines</c>.
    /// </summary>
    public static string? ReceiptLineField(string? field, IReadOnlyList<int> receiptLineOf)
    {
        if (field is null || !field.StartsWith("lines[", StringComparison.Ordinal))
        {
            return field;
        }

        var close = field.IndexOf(']', StringComparison.Ordinal);
        if (close < 0 || !int.TryParse(field.AsSpan(6, close - 6), NumberStyles.None, CultureInfo.InvariantCulture, out var posting))
        {
            return field;
        }

        return posting < receiptLineOf.Count ? $"lines[{receiptLineOf[posting]}]{field[(close + 1)..]}" : "lines";
    }

    /// <summary>The row version as the client carries it.</summary>
    public static string Version(byte[] rowVersion) => Convert.ToBase64String(rowVersion);

    /// <summary>The row version a client sent; null when it is empty or not one.</summary>
    public static byte[]? ParseVersion(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return null;
        }

        var buffer = new byte[8];
        return Convert.TryFromBase64String(version.Trim(), buffer, out var written) && written == 8 ? buffer : null;
    }
}
