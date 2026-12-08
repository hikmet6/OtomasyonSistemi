using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>
/// The reservation (Ayırma) rules that need no database (issue 11): the document's id comes from the form's key, so the
/// same form sent twice is the same document; the last day defaults to a week; it holds through its last day and never
/// ends by itself; an extension only moves it forward.
/// </summary>
internal static class ReservationRules
{
    /// <summary>The default length of a reservation in days (Seçilen varsayılan 3; a code constant, no setting screen).</summary>
    public const int DefaultDays = ReservationLimits.DefaultDays;

    public const int CodeLength = 20;

    public const int NoteLength = 500;

    public const string PastMessage = "Ayırma süresi geçmiş bir gün olamaz.";

    public const string ExtendMessage = "Süre yalnız ileri bir tarihe uzatılır.";

    public const string NothingLeftMessage = "Bu ayırmada kalan mal yok.";

    public const string ClosedMessage = "Bu ayırma kapandı.";

    public const string ClosedAreaMessage = "Bu lokasyonda Ayrılanlar alanı kapalı.";

    public const string KeyRequiredMessage = "İşlem anahtarı gerekli.";

    /// <summary>
    /// The document id of a form's key: the first 16 bytes of SHA-256("reservation:" + company + ":" + key). Not a Guid v7:
    /// the same key must give the same document, so the posting's request hash (which names the document) stays the same.
    /// </summary>
    public static Guid IdFor(Guid companyId, string key)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"reservation:{companyId:D}:{key}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    public static DateOnly DefaultExpiry(DateOnly today) => today.AddDays(DefaultDays);

    /// <summary>
    /// The latest last day any reservation may have, counted from today (review 11, N4: a typo such as 2099 is refused).
    /// A default changeable later, like <see cref="DefaultDays"/>.
    /// </summary>
    public const int MaxDays = ReservationLimits.MaxDays;

    /// <summary>Names the default it enforces, so a changed default changes the message too (review 11 fix round, R7).</summary>
    public static readonly string LongerNeedsExtendMessage =
        $"Ayırma en çok {DefaultDays} gün için açılır; daha uzun süre için süre uzatma yetkisi gerekir.";

    public const string TooFarMessage = "Ayırmanın son günü en çok bir yıl sonrası olabilir.";

    /// <summary>
    /// The latest last day a user may open a reservation with: the default week, or a year for one who may extend
    /// reservations anyway (review 11, M3: opening one for longer would get around "Süre uzat").
    /// </summary>
    public static DateOnly LatestExpiry(DateOnly today, bool mayExtend) => today.AddDays(mayExtend ? MaxDays : DefaultDays);

    /// <summary>A last day may be today or later, and no later than <see cref="LatestExpiry"/>.</summary>
    public static string? CheckExpiry(DateOnly expiresAt, DateOnly today, bool mayExtend) =>
        expiresAt < today ? PastMessage
        : expiresAt > today.AddDays(MaxDays) ? TooFarMessage
        : expiresAt > LatestExpiry(today, mayExtend) ? LongerNeedsExtendMessage
        : null;

    /// <summary>A reservation holds until the evening of its last day; the day after, it is expired (and still holds its goods).</summary>
    public static bool IsExpired(DateOnly expiresAt, DateOnly today) => expiresAt < today;

    /// <summary>How many days the last day is behind ("Süresi doldu · 3 gün"); 0 while it holds.</summary>
    public static int DaysOver(DateOnly expiresAt, DateOnly today) => Math.Max(0, today.DayNumber - expiresAt.DayNumber);

    /// <summary>An extension moves the last day forward, never to a day already gone nor past a year from today.</summary>
    public static string? CheckExtension(DateOnly current, DateOnly requested, DateOnly today) =>
        requested < today ? PastMessage
        : requested <= current ? ExtendMessage
        : requested > today.AddDays(MaxDays) ? TooFarMessage
        : null;

    public static string CodeFor(long number) => string.Create(CultureInfo.InvariantCulture, $"AYR-{number:D6}");
}
