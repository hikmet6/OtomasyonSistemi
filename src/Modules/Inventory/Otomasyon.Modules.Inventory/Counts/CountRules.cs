using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Counts;

/// <summary>
/// The shelf count rules that need no database (issue 12, ADR 0010): the count's id comes from the form's key, so the
/// same form sent twice is the same count; its code; and which step each status allows. Counting and PendingApproval
/// are open and hold the shelf's lock (an area's only while it is counted, T2-10).
/// </summary>
internal static class CountRules
{
    public const int CodeLength = 20;

    public const string NotFoundMessage = "Sayım bulunamadı.";

    public const string NoAccessMessage = "Bu lokasyonun sayımlarına erişiminiz yok.";

    public const string NoOperateMessage = "Bu lokasyonda sayım yetkiniz yok.";

    public const string KeyRequiredMessage = "İşlem anahtarı gerekli.";

    public const string NotCountableMessage = "Yalnız raflar, Gelenler ve Hasarlı sayılır.";

    public const string InactiveMessage = "Pasif raf sayılamaz.";

    public const string NotCountingMessage = "Sayım artık sayılmıyor; satır eklenemez ve değiştirilemez.";

    public const string NotFinishedMessage = "Sayım henüz bitmedi.";

    public const string NotPendingMessage = "Sayım onay beklemiyor.";

    public const string ConfirmEmptyMessage = "Satır yok; rafın boş olduğunu onaylayın.";

    /// <summary>The same of an area (T2-10).</summary>
    public const string ConfirmEmptyAreaMessage = "Satır yok; sayılan alanın boş olduğunu onaylayın.";

    public const string ReturnNoteMessage = "Yeniden sayılma nedenini yazın.";

    public const string StampMessage = "Rafın stoğu ya da sayım siz bakarken değişti; ekranı yenileyin.";

    public const string AreaStampMessage = "Sayım siz bakarken değişti; ekranı yenileyin.";

    /// <summary>An area's shortage can no longer be taken: the goods left after the finish (T2-10, K2).</summary>
    public const string GoneSinceMessage = "Sayımdan sonra buradan mal çıkmış; 'Yeniden say' ile geri gönderin.";

    /// <summary>Hasarlı holds the shortage only in goods of a receipt, which its decision alone moves (T2-10, K5).</summary>
    public const string HeldGoodsMessage = "Eksik, karar bekleyen maldan; önce uyuşmazlığı sonuçlandırın.";

    /// <summary>The mistake an area's count found may have been put right since; its difference would write it twice (T2-10, K2).</summary>
    public const string CorrectedSinceMessage =
        "Sayımdan sonra bu maldan bir kayıt düzeltilmiş; fark iki kez yazılmasın diye 'Yeniden say' ile geri gönderin.";

    /// <summary>Goods counted over stood in the area before they were booked, and are in the stock now (T2-10, review E-C-1).</summary>
    public static string BookedSinceMessage(string documentCode) =>
        $"Bu maldan sayımdan sonra {documentCode} ile giriş yapılmış; sayılan mal o olabilir. 'Yeniden say' ile geri gönderin.";

    /// <summary>Why a shortage cannot be taken: all of it lies there still and waits for a decision, which only goods in Hasarlı do; or it left.</summary>
    public static string ShortOfGoodsMessage(BinKind place, bool stillThere) =>
        stillThere && place == BinKind.Damaged ? HeldGoodsMessage : GoneSinceMessage;

    public static readonly string LinesFullMessage =
        $"Bir sayımda en çok {CountLimits.MaxLines} satır olur; sayımı bitirin ve rafın kalanını yeni bir sayımla sayın.";

    /// <summary>The same of an area: it has no rest that could wait for another count, what is not on the list counts as 0.</summary>
    public static readonly string LinesFullAreaMessage = $"Bir sayımda en çok {CountLimits.MaxLines} satır olur; aynı ürünün satırlarını birleştirin.";

    public const string LineConflictMessage = "Bu satır başka bilgilerle girildi; ekranı yenileyin.";

    public const string LineNotFoundMessage = "Sayım satırı bulunamadı.";

    public const string ConditionRequiredMessage = "Muhafaza durumunu seçin.";

    public const string CancelPendingMessage = "Onay bekleyen sayımı yalnız onaylayan iptal eder.";

    public const string ApprovedElsewhereMessage = "Sayım başka bir onayla onaylandı.";

    public const string ReturnedMessage = "Sayım yeniden saymaya gönderildi.";

    public const string SubmittedMessage = "Sayım bitirildi; onay bekliyor.";

    public const string ApprovedMessage = "Sayım onaylandı.";

    public const string CancelledMessage = "Sayım iptal edildi.";

    /// <summary>The numbers the approver saw are not those of now; an area's stock has no part in it.</summary>
    public static string StampMessageOf(bool isArea) => isArea ? AreaStampMessage : StampMessage;

    /// <summary>What a step that met (or lost to) another step on the same count answers: what the count became (review 12, M-4).</summary>
    public static string MovedOnMessage(CountStatus now) => now switch
    {
        CountStatus.Counting => ReturnedMessage,
        CountStatus.PendingApproval => SubmittedMessage,
        CountStatus.Approved => ApprovedMessage,
        _ => CancelledMessage,
    };

    /// <summary>
    /// A surplus counted in a condition that may take no goods any more (made passive, or the card's category stopped
    /// tracking conditions since): the approver sends the count back so the counter fixes the line (review 12, M-3).
    /// </summary>
    public static string ConditionGoneMessage(string internalCode) =>
        $"{internalCode} sayıldığı muhafaza durumuna artık yazılamaz (durum pasif ya da kategoride takip edilmiyor). "
        + "Sayımı \"Yeniden say\" ile geri gönderin; sayan satırın durumunu düzeltsin.";

    /// <summary>The bin is already under a count: "Bu raf SAY-000007 sayımında.", "Gelenler SAY-000007 sayımında.".</summary>
    public static string InCountMessage(string code, BinKind place = BinKind.Shelf) =>
        $"{(place == BinKind.Shelf ? "Bu raf" : MovementTexts.AreaName(place))} {code} sayımında.";

    /// <summary>An area whose finished count waits for its approval: it is open, and takes no second count until then (T2-10).</summary>
    public static string AwaitsApprovalMessage(string code, BinKind area) =>
        $"{MovementTexts.AreaName(area)} için {code} onay bekliyor; önce onaylanmalı ya da iptal edilmeli.";

    /// <summary>
    /// The count id of a form's key: the first 16 bytes of SHA-256("count:" + company + ":" + key). Not a Guid v7: the same
    /// key must give the same count (and so the same lock).
    /// </summary>
    public static Guid IdFor(Guid companyId, string key)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"count:{companyId:D}:{key}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    public static string CodeFor(long number) => string.Create(CultureInfo.InvariantCulture, $"SAY-{number:D6}");

    /// <summary>Counting and PendingApproval are open: the shelf is locked; an area only while Counting (T2-10).</summary>
    public static bool IsOpen(CountStatus status) => status is CountStatus.Counting or CountStatus.PendingApproval;

    public static bool CanEditLines(CountStatus status) => status == CountStatus.Counting;

    public static bool CanSubmit(CountStatus status) => status == CountStatus.Counting;

    public static bool CanReturn(CountStatus status) => status == CountStatus.PendingApproval;

    public static bool CanApprove(CountStatus status) => status == CountStatus.PendingApproval;

    public static bool CanCancel(CountStatus status) => IsOpen(status);

    /// <summary>An open count started before this instant is stale ("24 saatten uzun süredir açık").</summary>
    public static DateTimeOffset StaleBefore(DateTimeOffset now) => now.AddHours(-CountLimits.StaleHours);

    public static bool IsStale(CountStatus status, DateTimeOffset startedAt, DateTimeOffset now) => IsOpen(status) && startedAt < StaleBefore(now);
}
