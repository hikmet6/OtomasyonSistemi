using System.Globalization;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>
/// The pure rules of the opening stock import (issue 14, ADR 0012): its columns with the owner's headers as aliases, the
/// opening and receipt dates (K3), the storage condition of a row (K2), the balance a row adds to (K4), a part's
/// idempotency key (K9), the quantity checks the posting would make (K7) and the texts of the dry run.
/// </summary>
internal static class OpeningStockRules
{
    public const string BrandColumn = "Marka";
    public const string CategoryColumn = "Kategori";
    public const string BaseCodeColumn = "Ana kod";
    public const string DesignationColumn = "Tam kod";
    public const string QuantityColumn = "Miktar";
    public const string UnitColumn = "Birim";
    public const string ConditionColumn = "Muhafaza durumu";
    public const string ShelfColumn = "Raf kodu";
    public const string LocationColumn = "Lokasyon kodu";
    public const string ReceiptDateColumn = "Giriş tarihi";

    /// <summary>The most row numbers a bulk warning lists.</summary>
    public const int ListedRows = 20;

    public static IReadOnlyList<ExcelColumn> Columns { get; } =
    [
        new(BrandColumn, Required: true,
            Description: "Kartın markası. Olmayan marka yazımda açılır (deneme sayar).", Example: "ORS"),
        new(CategoryColumn, Required: true,
            Description: "Kategori adı ya da kod öneki. Yeni kart bu kategoride açılır; var olan kartta yalnız bilgidir. Olmayan kategori açılmaz.",
            Example: "RLM") { Aliases = ["Tür"] },
        new(BaseCodeColumn, ExcelColumnKind.Code,
            Description: "İsteğe bağlı denetim: tam koddan okunan ana kodla uyuşmazsa uyarı verilir; kart tam koddan okunanla açılır.",
            Example: "6004") { Aliases = ["Ürün Kodu"] },
        new(DesignationColumn, ExcelColumnKind.Code, Required: true,
            Description: "Kartın tam kodu. Marka + tam kod bir kart: yoksa açılır, varsa değiştirilmez.", Example: "6004 ZZ C3")
            { Aliases = ["Ürün Adı"] },
        new(QuantityColumn, ExcelColumnKind.Number, Required: true,
            Description: "Raftaki miktar, Birim sütunundaki birimle. Sıfırdan büyük; kesirsiz birimde tam sayı.", Example: "16")
            { Aliases = ["Stok"] },
        new(UnitColumn, Required: true,
            Description: "Birim adı ya da simgesi. Var olan kartta kartın birimi ya da ek birimlerinden biri olmalı.", Example: "Adet"),
        new(ConditionColumn,
            Description: "Muhafaza durumu adı (Stok › Muhafaza Durumları). Boşsa Belirtilmemiş. Kategori muhafaza takip etmiyorsa yazılan yok sayılır.",
            Example: "Kutulu") { Aliases = ["Muhafaza_Durumu"] },
        new(ShelfColumn, ExcelColumnKind.Code, Required: true,
            Description: $"Raf kodu: A-Z harf, rakam, tire ve nokta; en çok {BinCodeRules.MaxLength} karakter. Olmayan raf yazımda açılır.",
            Example: "AA07"),
        new(LocationColumn, Required: true,
            Description: "Lokasyonun kodu ya da adı (Lokasyonlar ekranı). Olmayan lokasyon açılmaz.", Example: "DEPO1")
            { Aliases = ["Lokasyon"] },
        new(ReceiptDateColumn, ExcelColumnKind.Date,
            Description: "Partinin giriş tarihi, gg.aa.yyyy. Boşsa ekrandaki Açılış tarihi. İleri tarih olamaz.", Example: "01.09.2026"),
    ];

    /// <summary>The opening date the screen sent (<c>yyyy-MM-dd</c>, or <c>gg.aa.yyyy</c>); blank is today. Never in the future (K3).</summary>
    public static (DateOnly Date, string? Problem) OpeningDate(string? parameter, DateOnly today)
    {
        if (string.IsNullOrWhiteSpace(parameter))
        {
            return (today, null);
        }

        if (!ExcelValue.TryDate(parameter, out var date, out _))
        {
            return (today, $"Açılış tarihi okunamadı: '{parameter.Trim()}'. gg.aa.yyyy biçiminde yazın (ör. 09.12.2026).");
        }

        return date > today ? (date, "Açılış tarihi ileri bir tarih olamaz.") : (date, null);
    }

    /// <summary>A row's receipt date: its Giriş tarihi cell, else the opening date; never in the future (K3).</summary>
    public static (DateOnly Date, string? Problem) ReceiptDate(string cell, DateOnly opening, DateOnly today)
    {
        if (string.IsNullOrWhiteSpace(cell))
        {
            return (opening, null);
        }

        if (!ExcelValue.TryDate(cell, out var date, out var error))
        {
            return (opening, error);
        }

        return date > today ? (date, "Giriş tarihi ileri bir tarih olamaz.") : (date, null);
    }

    /// <summary>
    /// A row's storage condition (K2). Blank is Belirtilmemiş, sent explicitly. A named one is matched folded among the
    /// active conditions; where the card's category does not track conditions, a written one (other than Belirtilmemiş) is
    /// <see cref="Condition.Ignored"/> and Belirtilmemiş is written.
    /// </summary>
    public static (Guid? Id, bool Ignored, string? Problem) Condition(string text, bool tracks, IReadOnlyList<StorageConditionInfo> conditions)
    {
        var unspecified = conditions.FirstOrDefault(c => c.IsUnspecified)?.Id;
        if (string.IsNullOrWhiteSpace(text))
        {
            return (unspecified, false, null);
        }

        var folded = SearchText.Fold(text);
        var match = conditions.FirstOrDefault(c => c.IsActive && SearchText.Fold(c.Name) == folded);
        if (!tracks)
        {
            return (unspecified, match is not { IsUnspecified: true }, null);
        }

        return match is null
            ? (null, false, $"Muhafaza durumu bulunamadı ya da pasif: '{text.Trim()}' (Stok › Muhafaza Durumları'ndaki adı yazın).")
            : (match.Id, false, null);
    }

    /// <summary>The bulk warning for the rows whose condition was ignored (K2): "yazılacak" in a dry run, "yazıldı" after the write (B2).</summary>
    public static string IgnoredConditionsWarning(IReadOnlyList<int> rows, bool written) =>
        $"{rows.Count} satırda muhafaza yazılı ama kategori takip etmiyor; Belirtilmemiş {(written ? "yazıldı" : "yazılacak")}: {RowList(rows)}.";

    /// <summary>
    /// The bulk warning for the rows whose Ana kod differs from the base code read from the full code (K5):
    /// (row, written, read), at most <see cref="ListedRows"/> listed.
    /// </summary>
    public static string BaseCodeWarning(IReadOnlyList<(int Row, string Written, string Read)> rows)
    {
        var listed = string.Join(", ", rows.Take(ListedRows).Select(r => $"{r.Row}. satır ({r.Written} ↔ {r.Read})"));
        var more = rows.Count > ListedRows ? $" ve {rows.Count - ListedRows} satır daha" : string.Empty;
        return $"{rows.Count} satırda Ana kod, Tam koddan okunanla uyuşmuyor: {listed}{more}; kart tam koddan okunan ana kodla açılır.";
    }

    /// <summary>
    /// Review F-1: which rows a part holds, as 16 hex characters of SHA-256 over its sorted row numbers. The same file hash
    /// means the same cells per row number, so the set of row numbers identifies the part: a resume whose parts hold other
    /// rows than the written ones (a reader or grouping change between the stop and the resume) is refused, even when every
    /// part keeps its size.
    /// </summary>
    public static string PartFingerprint(IEnumerable<int> rowNumbers)
    {
        var text = string.Join(",", rowNumbers.Order().Select(n => n.ToString(CultureInfo.InvariantCulture)));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..16];
    }

    /// <summary>A part's movement note: its opening date (M-5) and its rows' fingerprint (F-1).</summary>
    public static string PartNote(DateOnly openingDate, string fingerprint) =>
        string.Create(CultureInfo.InvariantCulture, $"{OpeningDateNotePrefix}{openingDate:dd.MM.yyyy}{FingerprintSeparator}{fingerprint}");

    /// <summary>The opening date and the fingerprint a part's note keeps; null where it has none.</summary>
    public static (DateOnly? OpeningDate, string? Fingerprint) ReadPartNote(string? note)
    {
        if (note is null || !note.StartsWith(OpeningDateNotePrefix, StringComparison.Ordinal))
        {
            return (null, null);
        }

        var rest = note[OpeningDateNotePrefix.Length..];
        var separator = rest.IndexOf(FingerprintSeparator, StringComparison.Ordinal);
        var dateText = separator < 0 ? rest : rest[..separator];
        DateOnly? date = DateOnly.TryParseExact(dateText, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
        return (date, separator < 0 ? null : rest[(separator + FingerprintSeparator.Length)..]);
    }

    /// <summary>The start of a part's note (<see cref="PartNote"/>).</summary>
    public const string OpeningDateNotePrefix = "Açılış tarihi: ";

    private const string FingerprintSeparator = "; satırlar: ";

    /// <summary>
    /// Review 14, platform N3: a receipt date before 2000 is legal (old stock) but more likely a typo (a number cell <c>1</c>
    /// reads as 31.12.1899), and FIFO would treat it as the oldest batch: a warning, not an error.
    /// </summary>
    public static bool IsVeryOld(DateOnly date) => date < new DateOnly(2000, 1, 1);

    /// <summary>The bulk warning for the rows whose receipt date <see cref="IsVeryOld"/>.</summary>
    public static string VeryOldDateWarning(IReadOnlyList<int> rows) =>
        $"{rows.Count} satırda giriş tarihi 01.01.2000'den önce: {RowList(rows)}. Yazım hatası olabilir; tarih doğruysa böyle yazılır.";

    /// <summary>M-4: the rows of lot-tracked cards; the opening has no lot column, so their batches have no lot.</summary>
    public static string LotWarning(IReadOnlyList<int> rows) =>
        $"{rows.Count} satırın kartı lot takipli; açılış lotsuz yazılır: {RowList(rows)}.";

    /// <summary>How many examples a warning that names cards and shelves lists.</summary>
    public const int ListedExamples = 5;

    /// <summary>
    /// I-2, F-2: the rows whose card another import (or the seed) already opened on another shelf of the same location (row,
    /// full code, location / shelf). Not an error (K1 is per card and shelf), but the likeliest correction of an opening is a
    /// mistyped shelf; the advice says to check the old shelf first, never to zero it blindly.
    /// </summary>
    public static string OtherShelfWarning(IReadOnlyList<(int Row, string Designation, string Shelf)> rows)
    {
        var listed = string.Join("; ", rows.Take(ListedExamples).Select(r => $"{r.Row}. satır: {r.Designation.Trim()} daha önce {r.Shelf} rafına açılışla yazıldı"));
        var more = rows.Count > ListedExamples ? $" ve {rows.Count - ListedExamples} satır daha" : string.Empty;
        return $"{rows.Count} satırın kartı bu lokasyonda daha önce başka bir rafa açılışla yazılmış: {listed}{more}. "
            + "İkisi de doğru olabilir; raf kodunu düzelttiyseniz önce eski rafı kontrol edin, yanlışsa Raf Sayımı ile düzeltin.";
    }

    /// <summary>The dry run's note on the affixes the dictionary lacks: token (cards), most cards first.</summary>
    public static string UndefinedAffixesNote(IReadOnlyDictionary<string, int> cardsByToken)
    {
        var listed = string.Join(", ", cardsByToken
            .OrderByDescending(t => t.Value).ThenBy(t => t.Key, StringComparer.Ordinal)
            .Take(ListedRows)
            .Select(t => $"{t.Key} ({t.Value} kart)"));
        var more = cardsByToken.Count > ListedRows ? $" ve {cardsByToken.Count - ListedRows} ek daha" : string.Empty;
        return $"{cardsByToken.Count} tanımsız ek var: {listed}{more} (Eşdeğerlik › Tanımsız Ekler'den sözlüğe ekleyin).";
    }

    /// <summary>
    /// The balance a row adds to (K4): card, shelf, condition and receipt date. The batch fingerprint of every row of one
    /// import differs only in its date (the source document is the import, cost and lot are blank), so rows with one key
    /// are one balance; anything else the row says (Üretim Tarihi) is not read.
    /// </summary>
    public static string BalanceKey(string cardKey, string shelfKey, Guid? conditionId, DateOnly receiptDate) =>
        string.Create(CultureInfo.InvariantCulture, $"{cardKey}\u001f{shelfKey}\u001f{conditionId:N}\u001f{receiptDate:yyyyMMdd}");

    /// <summary>A part's idempotency key (K9): the import and the part number; at most 46 characters.</summary>
    public static string PartKey(Guid importId, int partNo) =>
        string.Create(CultureInfo.InvariantCulture, $"import-{importId:N}-{partNo}");

    /// <summary>
    /// A quantity cell in base units, checked as the posting will check it (K7): a number, more than zero, three
    /// decimals at most, whole where the base unit is.
    /// </summary>
    public static (decimal Quantity, string? Problem) Quantity(string text, bool numberCell, decimal factor, bool baseAllowsFraction)
    {
        if (!ExcelValue.TryDecimal(text, out var entered, out var error, textCell: !numberCell))
        {
            return (0, error);
        }

        if (StockQuantityRules.Check(entered) is { } problem)
        {
            return (entered, problem);
        }

        return StockQuantityRules.ToBase(entered, factor, baseAllowsFraction);
    }

    /// <summary>
    /// K1: the card was opened on the shelf by another import (or the seed) that has not been reversed. The likeliest
    /// cause is a corrected file meeting the rows a stopped write already wrote (review platform M5): it says that first.
    /// </summary>
    public static string AlreadyOpened(string location, string shelf, DateOnly date) =>
        $"Bu kart bu rafa daha önce açılış olarak yazılmış ({location} / {shelf}, {date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}). "
        + "Yarıda kalmış bir yazmayı tamamlıyorsanız aynı dosyayı düzeltmeden yeniden yükleyin ya da bu satırı dosyadan silin. "
        + "Açılış bir kart ve raf için bir kez yazılır: yanlış miktarı Raf Sayımı (gerekçe 'Açılış stoğundaki hata'), eksiği Stok Giriş › Düzeltme girişi ile düzeltin.";

    private static string RowList(IReadOnlyList<int> rows) =>
        string.Join(", ", rows.Take(ListedRows)) + ". satır" + (rows.Count > ListedRows ? $" ve {rows.Count - ListedRows} satır daha" : string.Empty);
}

/// <summary>
/// The counts of an opening dry run: new cards, new shelves (location / code), batches (card and receipt date) and the
/// rows that merge into one balance (K4). Fed one valid row at a time, across parts.
/// </summary>
internal sealed class OpeningTally
{
    private readonly HashSet<string> newCards = new(StringComparer.Ordinal);
    private readonly List<string> newShelves = [];
    private readonly HashSet<string> shelfKeys = new(StringComparer.Ordinal);
    private readonly HashSet<string> batches = new(StringComparer.Ordinal);
    private readonly HashSet<string> balances = new(StringComparer.Ordinal);

    public int Rows { get; private set; }

    public void Row(string cardKey, bool isNewCard, string location, string shelf, bool newShelf, Guid? conditionId, DateOnly receiptDate)
    {
        Rows++;
        if (isNewCard)
        {
            newCards.Add(cardKey);
        }

        var shelfKey = $"{location} / {shelf}";
        if (newShelf && shelfKeys.Add(shelfKey))
        {
            newShelves.Add(shelfKey);
        }

        batches.Add(string.Create(CultureInfo.InvariantCulture, $"{cardKey}\u001f{receiptDate:yyyyMMdd}"));
        balances.Add(OpeningStockRules.BalanceKey(cardKey, shelfKey, conditionId, receiptDate));
    }

    public IReadOnlyList<string> Notes()
    {
        var notes = new List<string>();
        if (newCards.Count > 0)
        {
            notes.Add($"{newCards.Count} yeni kart açılacak.");
        }

        if (newShelves.Count > 0)
        {
            var listed = string.Join(", ", newShelves.Take(OpeningStockRules.ListedRows));
            var more = newShelves.Count > OpeningStockRules.ListedRows ? $" ve {newShelves.Count - OpeningStockRules.ListedRows} raf daha" : string.Empty;
            notes.Add($"{newShelves.Count} yeni raf açılacak: {listed}{more}.");
        }

        if (Rows > 0)
        {
            notes.Add($"{batches.Count} parti yazılacak.");
        }

        if (balances.Count < Rows)
        {
            notes.Add($"{Rows} satır {balances.Count} bakiyede birleşir.");
        }

        return notes;
    }
}
