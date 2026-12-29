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
    /// What of the goods standing in Gelenler is counted: a document has or gets the rest, which would come into the stock twice
    /// (T2-10, review E-C-1). Said to every counter, whatever waits there, so it tells nothing of the system. Three lines on a phone.
    /// </summary>
    public const string OnlyToShelve = "Yalnız raflanmayı bekleyen malı sayın; kontrolü bitmemiş, teslim alınmamış, karar bekleyen ya da siparişe ayrılmış malı saymayın.";

    /// <summary>
    /// What the counter is asked to do. In Hasarlı everything counts, goods waiting for a decision too (T2-10, K5), which is not
    /// said: the count is blind.
    /// </summary>
    public static string BlindBand(BinKind place) => place switch
    {
        BinKind.Incoming => "Gelenler'deki ürünleri sayıp ekleyin.",
        BinKind.Damaged => "Hasarlı'daki her şeyi sayın.",
        _ => "Raftaki her ürünü sayıp ekleyin.",
    } + " Listede olmayan ürünler 0 sayılır." + (place == BinKind.Incoming ? $" {OnlyToShelve}" : string.Empty);

    /// <summary>"Sayımı bitir" while a product stands in the boxes that is no line yet (review of 10b).</summary>
    public const string NotAdded = "Yazdığınız ürün eklenmedi; önce Ekle'ye basın.";

    public const string StaleChip = "24 saatten uzun süredir açık";

    public const string NeverCounted = "Hiç sayılmadı";

    public static string ClosedWithoutDifference(BinKind place = BinKind.Shelf) =>
        $"Fark yok; sayım tamamlandı, {(place == BinKind.Shelf ? "raf kilidi kalktı" : $"{BinNames.KindOf(place)} açıldı")}.";

    public static string EmptyLabel(BinKind place = BinKind.Shelf) => $"{BinNames.KindOf(place)} boş";

    /// <summary>What an approver reads when the screen was behind; an area's shows the goods in documents and what moved since, too.</summary>
    public static string StampChanged(BinKind place = BinKind.Shelf) => place == BinKind.Shelf
        ? "Rafın stoğu ya da sayım siz bakarken değişti; ekran yenilendi. Farkları yeniden kontrol edin."
        : "Sayım, belgedeki mal ya da hareketler siz bakarken değişti; ekran yenilendi. Yeniden kontrol edin.";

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
    /// stops while it is counted, that Gelenler is best counted when little is left in it, and what in it is not counted.
    /// </summary>
    public static string StartQuestion(string binCode, DateTimeOffset? lastCountedAt, bool locksEntry = true, BinKind place = BinKind.Shelf) => (place, locksEntry) switch
    {
        (BinKind.Incoming, true) => "Gelenler sayıma açılacak. Sayım bitene kadar Gelenler'e mal giremez ve çıkamaz (mal kabul bitirme, transfer teslim alma, raflama). Önce raflayın, kalanı sayın. " + OnlyToShelve,
        (BinKind.Incoming, false) => "Gelenler sayıma açılacak. Sayım bitene kadar Gelenler'den mal çıkamaz (raflama, toplama). Önce raflayın, kalanı sayın. " + OnlyToShelve,
        (BinKind.Damaged, true) => "Hasarlı sayıma açılacak. Sayım bitene kadar Hasarlı'ya mal giremez ve çıkamaz (mal kabul bitirme, Hasarlıya al, uyuşmazlık kararı, fire, rafa geri alma).",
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

    /// <summary>The band after a count was finished and waits: it says so and no more, for the counter is not told what was found.</summary>
    public static string Sent(string binCode, BinKind place = BinKind.Shelf) => place == BinKind.Shelf
        ? $"Sayım gönderildi. Onaylanana kadar {binCode} rafı kilitli kalır."
        : $"Sayım gönderildi, onay bekliyor. {BinNames.KindOf(place)} açıldı.";

    /// <summary>Why a count takes no lines here.</summary>
    public static string ReadOnlyNote(CountStatus status, BinKind place) => (status, place == BinKind.Shelf) switch
    {
        (CountStatus.PendingApproval, true) => "Sayım bitti, onay bekliyor. Onaylanana kadar raf kilitli kalır.",
        (CountStatus.PendingApproval, false) => $"Sayım bitti, onay bekliyor. {BinNames.KindOf(place)} açıldı.",
        (CountStatus.Approved, true) => "Sayım onaylandı; raf kilidi kalktı.",
        (CountStatus.Approved, false) => "Sayım onaylandı.",
        (CountStatus.Cancelled, true) => "Sayım iptal edildi; stok değişmedi, raf kilidi kalktı.",
        (CountStatus.Cancelled, false) => $"Sayım iptal edildi; stok değişmedi, {BinNames.KindOf(place)} açık.",
        _ => "Bu sayımda satır giremezsiniz: sayma yetkiniz ya da bu lokasyonda işlem erişiminiz yok.",
    };

    /// <summary>After "Yeniden say": a shelf stayed locked all the while, an area is locked again.</summary>
    public static string SentBack(BinKind place) =>
        $"Sayım yeniden sayılmak üzere geri gönderildi; {(place == BinKind.Shelf ? "raf kilitli kalır" : $"{BinNames.KindOf(place)} yeniden kilitlendi")}.";

    /// <summary>What "Yeniden say" does to an area, before it is said (T2-10): it shuts at once and is counted from the start. A shelf stays as it is: nothing.</summary>
    public static string? ReturnWarning(BinKind place, bool locksEntry = true) => place == BinKind.Shelf ? null
        : $"{BinNames.KindOf(place)} bu arada açıktı; sayım baştan yapılır. Geri gönderince {BinNames.KindOf(place)} hemen yeniden kilitlenir: sayım bitene kadar mal {(locksEntry ? "giremez ve çıkamaz" : "çıkamaz")}.";

    /// <summary>What "İptal et" asks: an area is shut while it is counted, and open once it was.</summary>
    public static string CancelQuestion(BinKind place, CountStatus status) =>
        $"Sayım iptal edilsin mi? Stok değişmez, {(place, status) switch
        {
            (BinKind.Shelf, _) => "raf kilidi kalkar",
            (_, CountStatus.Counting) => $"{BinNames.KindOf(place)} yeniden açılır",
            _ => $"{BinNames.KindOf(place)} açık kalır",
        }}; girilen satırlar kayıtta kalır.";

    public static string Cancelled(BinKind place) => $"Sayım iptal edildi; {(place == BinKind.Shelf ? "raf kilidi kalktı" : $"{BinNames.KindOf(place)} açık")}.";

    /// <summary>The band of a count sent back to counting; an area's lines are gone, since it was open meanwhile.</summary>
    public static string Returned(string note, BinKind place = BinKind.Shelf) =>
        $"Onaylayan yeniden sayılmasını istedi: {note}" + (place == BinKind.Shelf ? string.Empty : $" · {BinNames.KindOf(place)} bu arada açıktı; baştan sayın.");

    /// <summary>
    /// The approval dialog: "{a} ürün eksik, {b} ürün fazla olarak yazılacak. Onaylanınca raf kilidi kalkar.", leaving out a
    /// side with nothing on it (review 12, platform N9). An area has been open since: the difference goes onto what is there now,
    /// and a movement written since may have been the same goods (review E-I-1).
    /// </summary>
    public static string ApproveQuestion(int shortages, int surpluses, BinKind place = BinKind.Shelf) =>
        (Sides(shortages, surpluses) is { Length: > 0 } sides ? $"{sides} olarak yazılacak." : "Fark kalmadı; sayım fark yazılmadan kapanır.")
        + (place == BinKind.Shelf ? " Onaylanınca raf kilidi kalkar." : " Fark bugünkü stoğa yazılır; aynı mal sayımdan sonra işlendiyse iki kez düzeltilmiş olur. Emin değilseniz 'Yeniden say' deyin.");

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

    public const string InDocumentsTitle = "Bu üründen belgede ya da yolda olan mal";

    /// <summary>What goods in a document mean for the difference, over or short (review E-C-1): no rule can tell, the approver may know.</summary>
    public const string MaybeCounted = "Sayılmış ya da yerinden alınmış olabilir; emin değilseniz 'Yeniden say' deyin.";

    /// <summary>Goods in a document, after its code: "Kontrolü bitmemiş mal kabul · 6205 · RLM-1 · 10 Adet".</summary>
    public static string InDocument(CountDocumentGoods goods) =>
        $"{StateOf(goods)} · {goods.Designation} · {goods.InternalCode} · {(goods.Quantity > 0 ? $"{SearchNames.Number(goods.Quantity)} {goods.BaseUnitName}" : "miktarı girilmemiş")}";

    private static string StateOf(CountDocumentGoods goods) => goods.State switch
    {
        CountDocumentState.AwaitingControl => "Kontrolü bitmemiş mal kabul",
        CountDocumentState.HeldInDamaged => "Hasarlı'da, mal kabule bağlı",
        CountDocumentState.InOutgoing => "Gidecekler'de",
        CountDocumentState.InReserved => "Ayrılanlar'da",
        CountDocumentState.ComingHere => "Yolda, buraya geliyor; teslim alınmamış",
        CountDocumentState.SentFromHere => "Buradan gönderildi, karşıda teslim alınmamış",
        CountDocumentState.SurplusHere => "Fazla geldi, gönderenin kararını bekliyor",
        CountDocumentState.SurplusFromHere => "Buradan fazla gitmiş, kararı verilmemiş",
        CountDocumentState.NotDispatched => "Hazırlanıyor, araç çıkışı işaretlenmemiş",
        CountDocumentState.NotShelved => "Raflanacak, raflandığı işaretlenmemiş",
        CountDocumentState.NotPicked => "Gelenler'den toplanacak, toplandığı işaretlenmemiş",
        _ => goods.State.ToString(),
    };

    public static string MovedSinceTitle(BinKind place) => $"Sayım bittikten sonra {(place == BinKind.Damaged ? "Hasarlı'da" : "Gelenler'de")} bu ürünlerin hareketi";

    /// <summary>One movement since the finish: "04.11.2026 01:30 · 6205 · RLM-1 · Raf taşıma RL-000003 · çıkan 2 Adet".</summary>
    public static string MovedSince(CountMovedSince moved) =>
        $"{Moment(moved.At)} · {moved.Designation} · {moved.InternalCode} · {MovementTexts.KindName(moved.Kind)}{(moved.DocumentCode is { } code ? $" {code}" : string.Empty)} · {(moved.CameIn ? "giren" : "çıkan")} {SearchNames.Number(moved.Quantity)} {moved.BaseUnitName}";

    /// <summary>What those movements mean for the difference (review E-I-1): no rule can tell, the approver may know.</summary>
    public const string MaybeBookedAlready = "Bu fark zaten işlenmiş olabilir; emin değilseniz 'Yeniden say' deyin.";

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
