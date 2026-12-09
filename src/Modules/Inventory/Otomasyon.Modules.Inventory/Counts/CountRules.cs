using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Counts;

/// <summary>
/// The shelf count rules that need no database (issue 12, ADR 0010): the count's id comes from the form's key, so the
/// same form sent twice is the same count; its code; and which step each status allows. Counting and PendingApproval
/// are open and hold the shelf's lock.
/// </summary>
internal static class CountRules
{
    public const int CodeLength = 20;

    public const string NotFoundMessage = "Sayım bulunamadı.";

    public const string NoAccessMessage = "Bu lokasyonun sayımlarına erişiminiz yok.";

    public const string NoOperateMessage = "Bu lokasyonda sayım yetkiniz yok.";

    public const string KeyRequiredMessage = "İşlem anahtarı gerekli.";

    public const string ShelvesOnlyMessage = "Yalnız raflar sayılır; Gelenler ve diğer alanlar sonraki sürümde.";

    public const string InactiveMessage = "Pasif raf sayılamaz.";

    public const string NotCountingMessage = "Sayım artık sayılmıyor; satır eklenemez ve değiştirilemez.";

    public const string NotFinishedMessage = "Sayım henüz bitmedi.";

    public const string NotPendingMessage = "Sayım onay beklemiyor.";

    public const string ClosedMessage = "Sayım kapandı.";

    public const string ConfirmEmptyMessage = "Satır yok; rafın boş olduğunu onaylayın.";

    public const string ReturnNoteMessage = "Yeniden sayılma nedenini yazın.";

    public const string StampMessage = "Rafın stoğu ya da sayım siz bakarken değişti; ekranı yenileyin.";

    public const string LinesFullMessage = "Bir sayımda en çok 500 satır olur; sayımı bitirin ve rafın kalanını yeni bir sayımla sayın.";

    public const string LineConflictMessage = "Bu satır başka bilgilerle girildi; ekranı yenileyin.";

    public const string LineNotFoundMessage = "Sayım satırı bulunamadı.";

    public const string ConditionRequiredMessage = "Muhafaza durumunu seçin.";

    public const string CancelPendingMessage = "Onay bekleyen sayımı yalnız onaylayan iptal eder.";

    public const string ApprovedElsewhereMessage = "Sayım başka bir onayla onaylandı.";

    /// <summary>The bin is already under a count: "Bu raf SAY-000007 sayımında.".</summary>
    public static string InCountMessage(string code) => $"Bu raf {code} sayımında.";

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

    /// <summary>Counting and PendingApproval are open: the shelf is locked.</summary>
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
