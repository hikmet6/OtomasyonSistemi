using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>
/// Turkish texts and small readings the count screens share (issue 12). A shelf stays locked until its count is approved; an area
/// (Gelenler, Hasarlı) is open again as soon as it was counted (T2-10, K2), so its texts speak of no lock and name it.
/// </summary>
public static class CountTexts
{
    /// <summary>
    /// What the counter is asked to do. In Hasarlı everything counts, goods waiting for a decision too (T2-10, K5), which is not
    /// said: the count is blind.
    /// </summary>
    public static string BlindBand(BinKind place) => place switch
    {
        BinKind.Incoming => "Gelenler'deki her ürünü sayıp ekleyin.",
        BinKind.Damaged => "Hasarlı'daki her şeyi sayın.",
        _ => "Raftaki her ürünü sayıp ekleyin.",
    } + " Listede olmayan ürünler 0 sayılır.";

    public const string StaleChip = "24 saatten uzun süredir açık";

    public const string NeverCounted = "Hiç sayılmadı";

    public static string ClosedWithoutDifference(BinKind place = BinKind.Shelf) =>
        $"Fark yok; sayım tamamlandı, {(place == BinKind.Shelf ? "raf kilidi kalktı" : $"{BinNames.KindOf(place)} açıldı")}.";

    public static string EmptyLabel(BinKind place = BinKind.Shelf) => $"{BinNames.KindOf(place)} boş";

    public const string EmptyShelfRequired = "Satır yok: rafın boş olduğunu işaretleyin ya da sayılan ürünleri ekleyin.";

    public static string StampChanged(BinKind place = BinKind.Shelf) =>
        (place == BinKind.Shelf ? "Rafın stoğu ya da sayım" : "Sayım") + " siz bakarken değişti; ekran yenilendi. Farkları yeniden kontrol edin.";

    /// <summary>The state as the chip writes it.</summary>
    public static string Status(CountStatus status) => status switch
    {
        CountStatus.Counting => "Sayılıyor",
        CountStatus.PendingApproval => "Onay bekliyor",
        CountStatus.Approved => "Onaylandı",
        CountStatus.Cancelled => "İptal",
        _ => status.ToString(),
    };

    /// <summary>The difference as words, the colour only helps: "Eksik 2", "Fazla 1", "Aynı".</summary>
    public static string Difference(decimal difference) => difference switch
    {
        < 0 => $"Eksik {SearchNames.Number(-difference)}",
        > 0 => $"Fazla {SearchNames.Number(difference)}",
        _ => "Aynı",
    };

    /// <summary>A count's code, shelf and state, the title of its screen: "SAY-000007 · AA03 · Sayılıyor".</summary>
    public static string Title(CountListItem header) => $"{header.Code} · {BinNames.Place(header.BinCode)} · {Status(header.Status)}";

    /// <summary>
    /// The question before a count opens; the content and quantities of the place are not shown (the count is blind). Without
    /// <paramref name="locksEntry"/> goods may still be put there meanwhile (setting <c>BlocksEntry</c> off). An area says which work
    /// stops while it is counted, and that Gelenler is best counted when little is left in it.
    /// </summary>
    public static string StartQuestion(string binCode, DateTimeOffset? lastCountedAt, bool locksEntry = true, BinKind place = BinKind.Shelf) => (place, locksEntry) switch
    {
        (BinKind.Incoming, true) => "Gelenler sayıma açılacak. Sayım bitene kadar Gelenler'e mal giremez ve çıkamaz (mal kabul bitirme, transfer teslim alma, raflama). Önce raflayın, kalanı sayın.",
        (BinKind.Incoming, false) => "Gelenler sayıma açılacak. Sayım bitene kadar Gelenler'den mal çıkamaz (raflama, toplama). Önce raflayın, kalanı sayın.",
        (BinKind.Damaged, true) => "Hasarlı sayıma açılacak. Sayım bitene kadar Hasarlı'ya mal giremez ve çıkamaz (hasarlı mal kabulü, Hasarlıya al, uyuşmazlık kararı, fire).",
        (BinKind.Damaged, false) => "Hasarlı sayıma açılacak. Sayım bitene kadar Hasarlı'dan mal çıkamaz (uyuşmazlık kararı, fire, rafa geri alma).",
        (_, true) => $"{binCode} rafı sayıma açılacak. Sayım bitip onaylanana kadar bu rafa mal giremez, raftan mal çıkamaz.",
        _ => $"{binCode} rafı sayıma açılacak. Sayım bitip onaylanana kadar raftan mal çıkamaz.",
    } + $" Son sayım: {LastCounted(lastCountedAt)}.";

    /// <summary>When a shelf was last counted, or "Hiç sayılmadı".</summary>
    public static string LastCounted(DateTimeOffset? at) => at is { } moment ? Day(moment) : NeverCounted;

    /// <summary>A moment's day in Istanbul (03.11.2026).</summary>
    public static string Day(DateTimeOffset moment) => OperationTexts.Date(ReservationDates.Today(moment));

    /// <summary>A moment in Istanbul with its time (03.11.2026 14:05).</summary>
    public static string Moment(DateTimeOffset moment) =>
        moment.ToOffset(IstanbulOffset(moment)).ToString("dd.MM.yyyy HH:mm", OperationTexts.Turkish);

    /// <summary>The finish dialog: "{n} satır gönderilecek. Listede olmayan ürünler 0 sayılır."</summary>
    public static string SubmitQuestion(int lines, BinKind place = BinKind.Shelf) => lines == 0
        ? $"Hiç satır yok. {BinNames.KindOf(place)} boşsa işaretleyip gönderin; sistemde {(place == BinKind.Shelf ? "bu rafta" : "orada")} mal varsa tümü eksik sayılır."
        : $"{lines} satır gönderilecek. Listede olmayan ürünler 0 sayılır.";

    /// <summary>The band after a count was finished with a difference.</summary>
    public static string Sent(string binCode, BinKind place = BinKind.Shelf) => place == BinKind.Shelf
        ? $"Sayım gönderildi. Onaylanana kadar {binCode} rafı kilitli kalır."
        : $"Sayım gönderildi. {BinNames.KindOf(place)} açıldı; fark onay bekliyor.";

    /// <summary>Why a count takes no lines here.</summary>
    public static string ReadOnlyNote(CountStatus status, BinKind place) => (status, place == BinKind.Shelf) switch
    {
        (CountStatus.PendingApproval, true) => "Sayım bitti, onay bekliyor. Onaylanana kadar raf kilitli kalır.",
        (CountStatus.PendingApproval, false) => $"Sayım bitti. {BinNames.KindOf(place)} açıldı; fark onay bekliyor.",
        (CountStatus.Approved, true) => "Sayım onaylandı; raf kilidi kalktı.",
        (CountStatus.Approved, false) => "Sayım onaylandı.",
        (CountStatus.Cancelled, true) => "Sayım iptal edildi; stok değişmedi, raf kilidi kalktı.",
        (CountStatus.Cancelled, false) => $"Sayım iptal edildi; stok değişmedi, {BinNames.KindOf(place)} açık.",
        _ => "Bu sayımda satır giremezsiniz: sayma yetkiniz ya da bu lokasyonda işlem erişiminiz yok.",
    };

    /// <summary>After "Yeniden say": a shelf stayed locked all the while, an area is locked again.</summary>
    public static string SentBack(BinKind place) =>
        $"Sayım yeniden sayılmak üzere geri gönderildi; {(place == BinKind.Shelf ? "raf kilitli kalır" : $"{BinNames.KindOf(place)} yeniden kilitlendi")}.";

    /// <summary>What "İptal et" asks: an area may be locked still, or open already.</summary>
    public static string CancelQuestion(BinKind place) =>
        $"Sayım iptal edilsin mi? Stok değişmez, {(place == BinKind.Shelf ? "raf kilidi kalkar" : $"{BinNames.KindOf(place)} açık kalır")}; girilen satırlar kayıtta kalır.";

    public static string Cancelled(BinKind place) => $"Sayım iptal edildi; {(place == BinKind.Shelf ? "raf kilidi kalktı" : $"{BinNames.KindOf(place)} açık")}.";

    /// <summary>The band of a count sent back to counting.</summary>
    public static string Returned(string note) => $"Onaylayan yeniden sayılmasını istedi: {note}";

    /// <summary>
    /// The approval dialog: "{a} ürün eksik, {b} ürün fazla olarak yazılacak. Onaylanınca raf kilidi kalkar.", leaving out a
    /// side with nothing on it (review 12, platform N9). An area has been open since: the difference goes onto what is there now.
    /// </summary>
    public static string ApproveQuestion(int shortages, int surpluses, BinKind place = BinKind.Shelf) =>
        (Sides(shortages, surpluses) is { Length: > 0 } sides ? $"{sides} olarak yazılacak." : "Fark kalmadı; sayım fark yazılmadan kapanır.")
        + (place == BinKind.Shelf ? " Onaylanınca raf kilidi kalkar." : " Fark bugünkü stoğa yazılır; sayımdan sonra girip çıkan mal değişmez.");

    /// <summary>The band after an approval.</summary>
    public static string Approved(ApproveCountResult result, BinKind place = BinKind.Shelf) =>
        (Sides(result.ShortageCount, result.SurplusCount) is { Length: > 0 } sides ? $"Sayım onaylandı: {sides} yazıldı." : "Sayım onaylandı; fark yazılmadı.")
        + (place == BinKind.Shelf ? " Raf kilidi kalktı." : string.Empty);

    public static string EntriesSinceStartTitle(BinKind place = BinKind.Shelf) => place switch
    {
        BinKind.Incoming => "Sayım sırasında Gelenler'e giren mal",
        BinKind.Damaged => "Sayım sırasında Hasarlı'ya giren mal",
        _ => "Sayım başladıktan sonra bu rafa giren mal",
    };

    /// <summary>What "Sistem" means for an area, which has been open since.</summary>
    public const string SystemAtFinish = "Sistem: sayım bittiği andaki miktar.";

    /// <summary>One entry the approver sees (review 12, platform I2): "6204-2RS · RLM-000001 · 3 Adet · 04.11.2026 01:30".</summary>
    public static string EntrySinceStart(CountEntrySinceStart entry) =>
        $"{entry.Designation} · {entry.InternalCode} · {SearchNames.Number(entry.Quantity)} {entry.BaseUnitName} · {Moment(entry.At)}";

    /// <summary>Goods in Hasarlı no shortage is written off, for the approver: "Karar bekliyor: MK-000012, 6204-2RS · RLM-000001 · Açık · 5 Adet".</summary>
    public static string Held(CountHeldGoods held) =>
        $"Karar bekliyor: {held.ReceiptCode}, {held.Designation} · {held.InternalCode} · {held.ConditionName} · {SearchNames.Number(held.Quantity)} {held.BaseUnitName}";

    private static string Sides(int shortages, int surpluses) => string.Join(", ", new[]
    {
        shortages > 0 ? $"{shortages} ürün eksik" : null,
        surpluses > 0 ? $"{surpluses} ürün fazla" : null,
    }.OfType<string>());

    /// <summary>"48 stoklu raftan 12'si sayıldı", with the suffix the number takes when read aloud in Turkish.</summary>
    public static string Progress(int shelves, int counted) => $"{shelves} stoklu raftan {counted}{Possessive(counted)} sayıldı";

    /// <summary>The totals under Sayım Farkları: "3 eksik, 1 fazla".</summary>
    public static string Totals(IEnumerable<CountDifferenceRow> rows)
    {
        var list = rows.ToList();
        return $"{list.Count(r => r.Difference < 0)} eksik, {list.Count(r => r.Difference > 0)} fazla";
    }

    /// <summary>
    /// The Turkish third-person possessive after a number written in digits ("12'si", "40'ı", "100'ü"): it follows the last
    /// word the number is read with, its vowel harmony and whether that word ends in a vowel.
    /// </summary>
    public static string Possessive(long number)
    {
        var word = LastWord(Math.Abs(number));
        var last = word[^1];
        var vowel = word.Last(IsVowel);
        var harmony = vowel switch
        {
            'a' or 'ı' => 'ı',
            'e' or 'i' => 'i',
            'o' or 'u' => 'u',
            _ => 'ü',
        };
        return IsVowel(last) ? $"'s{harmony}" : $"'{harmony}";
    }

    /// <summary>Whether a refusal says the shelf or the count changed under the approval screen (the 409 of the stamp).</summary>
    public static bool IsStale(ApiResult result) => result.Fields.ContainsKey("stamp");

    /// <summary>Istanbul's offset at a moment; Turkey keeps UTC+3 all year, used when the zone is unknown.</summary>
    private static TimeSpan IstanbulOffset(DateTimeOffset at) => Istanbul.Value?.GetUtcOffset(at) ?? TimeSpan.FromHours(3);

    /// <summary>The zone, looked up once (review 12, platform N6); null when the device has no usable zone data.</summary>
    private static readonly Lazy<TimeZoneInfo?> Istanbul = new(() =>
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return null;
        }
    });

    private static bool IsVowel(char letter) => "aeıioöuü".Contains(letter, StringComparison.Ordinal);

    private static string LastWord(long number)
    {
        if (number == 0)
        {
            return "sıfır";
        }

        string[] units = ["", "bir", "iki", "üç", "dört", "beş", "altı", "yedi", "sekiz", "dokuz"];
        string[] tens = ["", "on", "yirmi", "otuz", "kırk", "elli", "altmış", "yetmiş", "seksen", "doksan"];
        if (number % 10 != 0)
        {
            return units[number % 10];
        }

        if (number % 100 != 0)
        {
            return tens[number / 10 % 10];
        }

        if (number % 1000 != 0)
        {
            return "yüz";
        }

        if (number % 1_000_000 != 0)
        {
            return "bin";
        }

        return number % 1_000_000_000 != 0 ? "milyon" : "milyar";
    }
}
