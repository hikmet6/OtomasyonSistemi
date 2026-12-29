using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Counts;

/// <summary>The rules of a full count (Tam sayım, T2-10, K7 to K11) that need no database.</summary>
internal static class CountRoundRules
{
    public const string NotFoundMessage = "Tam sayım bulunamadı.";

    public const string NoOperateMessage = "Bu lokasyonda tam sayım başlatma ve bitirme yetkiniz yok.";

    public static readonly string NoteLengthMessage = $"Not en çok {CountRoundLimits.NoteLength} karakter olabilir.";

    /// <summary>A location has one at a time.</summary>
    public static string OpenMessage(string code) => $"Bu lokasyonda {code} tam sayımı sürüyor; önce onu bitirin.";

    public static string CodeFor(long number) => string.Create(CultureInfo.InvariantCulture, $"TS-{number:D6}");

    /// <summary>
    /// The id of a form's key: the first 16 bytes of SHA-256("count-round:" + company + ":" + key), so the same form sent again finds
    /// the same full count, and a count's key never does.
    /// </summary>
    public static Guid IdFor(Guid companyId, string key) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"count-round:{companyId:D}:{key}")).AsSpan(0, 16));

    /// <summary>
    /// Where a place stands (K9), from its open count and whether a count of it was finished since the full count began and closed.
    /// A shelf counted before and being counted again is being counted.
    /// </summary>
    public static CountRoundPlaceState StateOf(CountStatus? open, DateTimeOffset? openFinishedAt, bool counted, DateTimeOffset startedAt) => open switch
    {
        CountStatus.Counting => CountRoundPlaceState.Counting,
        CountStatus.PendingApproval => openFinishedAt >= startedAt ? CountRoundPlaceState.Pending : CountRoundPlaceState.EarlierPending,
        _ => counted ? CountRoundPlaceState.Counted : CountRoundPlaceState.NotCounted,
    };

    /// <summary>Counted for the progress: also what still waits for an approver.</summary>
    public static bool IsFinished(CountRoundPlaceState state) => state is CountRoundPlaceState.Pending or CountRoundPlaceState.Counted;
}
