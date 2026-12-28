using System.Security.Cryptography;
using System.Text;

namespace Otomasyon.Modules.Inventory.Picking;

/// <summary>
/// The rules of the "Bulunamadı" mark that need no database (T2-05). A mark moves no stock and holds nothing: it says that
/// a line's goods were not on a shelf, and asks for a count of that shelf.
/// </summary>
internal static class ShelfMissRules
{
    public const string NoStockMessage = "Bu rafta sistemde bu ürün yok.";

    public const string NotAShelfMessage = "Bulunamadı yalnız bir raf için işaretlenir.";

    public const string TaskClosedMessage = "Sayım görevi kapanmış; işaret geri alınamaz.";

    public const string NotFoundMessage = "İşaret bulunamadı.";

    /// <summary>
    /// The mark's id of a form's key: the first 16 bytes of SHA-256("shelfmiss:" + company + ":" + key), so a request whose
    /// answer was lost finds its own mark, even when the task has closed since.
    /// </summary>
    public static Guid IdFor(Guid companyId, string key)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"shelfmiss:{companyId:D}:{key}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    /// <summary>"Eksik" when the line had already taken some of its goods from that shelf, "Bulunamadı" when it took none.</summary>
    public static bool IsShort(decimal picked) => picked > 0;
}
