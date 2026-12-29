using System.Security.Cryptography;
using System.Text;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Picking;

/// <summary>
/// The rules of the "Bulunamadı" mark that need no database (T2-05). A mark moves no stock and holds nothing: it says that
/// a line's goods were not on a shelf, or in Gelenler (T2-10, K6), and asks for a count of that place.
/// </summary>
internal static class ShelfMissRules
{
    public static string NoStockMessage(BinKind place) => place == BinKind.Shelf ? "Bu rafta sistemde bu ürün yok." : "Sistemde Gelenler'de bu ürün yok.";

    /// <summary>Goods are picked from shelves and Gelenler, and both can be counted.</summary>
    public const string OtherPlaceMessage = "Bulunamadı yalnız bir raf ya da Gelenler için işaretlenir.";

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
