using System.Globalization;
using System.Security.Claims;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.Web.Ui.Auth;
using Otomasyon.Web.Ui.Excel;

namespace Otomasyon.Web.Ui.Reports;

/// <summary>
/// The report screens' pure texts (issue 15): the capped total ("10.000+"), a price ("12,50 TRY", "2,10 USD · kur 32,4"),
/// the condition split, and the screens' addresses (the filters in the address bar, so a link or a reload opens the same
/// list). The movement texts themselves (kinds, documents, "nereden nereye") are <see cref="MovementTexts"/>, which the
/// server writes with.
/// </summary>
public static class ReportTexts
{
    public const string MovementsPath = "/hareketler";

    public const string StockStatusPath = "/stok-durumu";

    public const string BinContentsPath = "/raf-icerigi";

    public const string SalesByCustomerPath = "/musteri-urun-satislari";

    public const string SalesByProductPath = "/urun-musteri-satislari";

    public const string SaleGroupsPath = "/esdeger-satislari";

    public const string IdleStockPath = "/hareketsiz-stok";

    public const string OpenPackagingPath = "/acik-muhafaza";

    public const string ExpiredReservationsPath = "/suresi-dolan-ayirmalar";

    public const string PurchasePath = "/alim-onerisi";

    public const string SalesByCustomerTitle = "Müşteri × Ürün Satışı";

    public const string SalesByProductTitle = "Ürün × Müşteri Satışı";

    public const string SaleGroupsTitle = "Eşdeğer Grup Satışı";

    public const string IdleStockTitle = "Hareketsiz Stok";

    public const string OpenPackagingTitle = "Açık / Eski Muhafazalı";

    public const string ExpiredReservationsTitle = "Süresi Dolan Ayırmalar";

    public const string PurchaseTitle = "Alım Önerisi";

    /// <summary>How many days a sales report opens with, today among them (D4).</summary>
    private const int SaleDays = 90;

    /// <summary>What the address says for "Tüm lokasyonlar" (T2-11): an address without filters opens at the remembered location.</summary>
    private const string EveryLocation = "tumu";

    /// <summary>What a reversed movement's chip says.</summary>
    public const string Reversed = "Geri alındı";

    /// <summary>The extra warning of Geri al on an opening part.</summary>
    public const string OpeningPartWarning = "Açılış aktarımının bir parçası (500 satıra kadar).";

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>"1.234", or "10.000+" when the count stopped at its cap.</summary>
    public static string Total(int total, bool capped) =>
        capped ? ReportLimits.MovementTotalCap.ToString("N0", Turkish) + "+" : total.ToString("N0", Turkish);

    /// <summary>"12,50 TRY"; a foreign currency with its rate: "2,10 USD · kur 32,4"; "—" when none was recorded.</summary>
    public static string Price(ReportPrice? price) =>
        price is null
            ? MovementTexts.None
            : $"{price.Amount.ToString("#,##0.00##", Turkish)} {price.Currency}" + (price.Rate is { } rate ? $" · kur {rate.ToString("0.######", Turkish)}" : string.Empty);

    /// <summary>The stock for sale by condition: "Kutulu 13 · Açık 3"; empty when there is none.</summary>
    public static string Conditions(IEnumerable<ReportConditionQuantity> shares) =>
        string.Join(" · ", shares.Select(s => $"{s.Name} {MovementTexts.Number(s.Quantity)}"));

    /// <summary>
    /// A document's text in the part that may wrap and the code that may not: "Müşteri siparişi · " and "MS-000004". The code
    /// is what <see cref="MovementTexts.DocumentLabel"/> writes last.
    /// </summary>
    public static (string Kind, string Code) DocumentParts(string document) =>
        document.LastIndexOf(" · ", StringComparison.Ordinal) is >= 0 and var at ? (document[..(at + 3)], document[(at + 3)..]) : (document, string.Empty);

    /// <summary>A movement's location, "DEPO1 → DEPO2" when the goods arrived at a second one (a transfer taken over).</summary>
    public static string Location(string? code, string? arrivedAt) =>
        code is null ? MovementTexts.None : arrivedAt is null ? code : $"{code} → {arrivedAt}";

    /// <summary>A quantity with its unit: "12 Adet".</summary>
    public static string Amount(decimal quantity, string? unit) => MovementTexts.Quantity(quantity, unit);

    /// <summary>Quantities that cannot be added up, per unit: "12 Adet · 3 Metre".</summary>
    public static string Quantities(IEnumerable<ReportUnitQuantity> quantities) => string.Join(" · ", quantities.Select(q => Amount(q.Quantity, q.BaseUnit)));

    /// <summary>Money per currency, never converted: "1.500,00 TRY · 10,00 USD"; "—" when nothing has a price.</summary>
    public static string Amounts(IReadOnlyList<ReportAmount>? amounts) =>
        amounts is not { Count: > 0 } ? MovementTexts.None : string.Join(" · ", amounts.Select(a => $"{a.Amount.ToString("#,##0.00", Turkish)} {a.Currency}"));

    /// <summary>"(pasif)" after the name of a card or a customer that is not in use any more; empty for one that is.</summary>
    public static string Passive(bool isActive) => isActive ? string.Empty : " (pasif)";

    /// <summary>The days a sales report opens with: the last 90 in Istanbul, today included.</summary>
    public static (DateOnly? From, DateOnly? To) LastDays(DateTimeOffset now)
    {
        var today = IstanbulTime.DayOf(now);
        return (today.AddDays(1 - SaleDays), today);
    }

    /// <summary>A number of days as the API reads it: "90,0" typed is 90.</summary>
    public static decimal? Days(decimal? typed) => typed is { } days && decimal.Truncate(days) == days ? decimal.Truncate(days) : typed;

    /// <summary>What is wrong with a number of days, before the API is asked; null when it can be asked for, or none is given.</summary>
    public static string? DaysProblem(decimal? days, int min, int max) =>
        days is not { } number || (decimal.Truncate(number) == number && number >= min && number <= max) ? null : $"Gün sayısı {min} ile {max} arasında bir tam sayı olmalı.";

    /// <summary>A customer looked up by an address, as the customer box holds it.</summary>
    public static PartyListItem Listed(PartySummary party) =>
        new(party.Id, party.Code, party.Title, party.Kind, party.IsCustomer, party.IsSupplier, party.IsActive, IsCandidate: party.IsCandidate);

    /// <summary>What the locations have of a card: "DEPO 5 · MAGAZA 3".</summary>
    public static string ByBranch(IEnumerable<IdleStockBranch> shares) => string.Join(" · ", shares.Select(s => $"{s.BranchCode} {MovementTexts.Number(s.Quantity)}"));

    /// <summary>
    /// A card's part in an Eşdeğer Grup Satışı row: "SKF: 30". Two cards of one brand are told apart by their full codes, and a card
    /// without a brand has only that.
    /// </summary>
    public static string Member(SaleGroupMember member, IReadOnlyList<SaleGroupMember> members)
    {
        var name = member.BrandName is not { } brand ? member.Designation
            : members.Count(m => m.BrandName == brand) > 1 ? $"{brand} {member.Designation}"
            : brand;
        return $"{name}: {MovementTexts.Number(member.Quantity)}{Passive(member.IsActive)}";
    }

    /// <summary>What to know of the history an Alım Önerisi rests on; null when its 90 days are full.</summary>
    public static string? PurchaseHistory(PurchaseDataDays days) => days.Last90 switch
    {
        0 => "Henüz satış yok; öneri yalnız bekleyen siparişlerden gelir.",
        < 30 => $"Öneri {days.Last90} günlük satışa dayanıyor; 90 gün dolmadı. Ortalama 30 güne bölünerek hesaplandı.",
        < 90 => $"Öneri {days.Last90} günlük satışa dayanıyor; 90 gün dolmadı.",
        _ => null,
    };

    /// <summary>What Alım Önerisi's on hand is made of, without the parts that are nothing: "Raf + Gelenler" 20, "Tahsisli" −4.</summary>
    public static IEnumerable<(string Name, string Quantity)> PurchaseParts(PurchaseStockParts stock) =>
        new (string Name, decimal Quantity)[]
        {
            ("Raf + Gelenler", stock.Shelf), ("Tahsisli", -stock.Allocated), ("Yolda", stock.OnTheWay), ("Gidecekler (transfer)", stock.Outgoing),
            ("Rafa geri alınacak", stock.PutBack), ("Kontrolde", stock.InControl),
        }
        .Where(part => part.Quantity != 0)
        .Select(part => (part.Name, (part.Quantity < 0 ? "−" : string.Empty) + MovementTexts.Number(Math.Abs(part.Quantity))));

    /// <summary>A card's own figures under its Alım Önerisi row; what was sold of it, not an average.</summary>
    public static IReadOnlyList<string> PurchaseFigures(PurchaseCard card) =>
    [
        $"Satış: 30 günde {MovementTexts.Number(card.Sales30)}", $"90 günde {MovementTexts.Number(card.Sales90)}", $"365 günde {MovementTexts.Number(card.Sales365)}",
        $"Eldeki {MovementTexts.Number(card.Stock.OnHand)}", $"Bekleyen {MovementTexts.Number(card.Waiting)}",
    ];

    /// <summary>
    /// Raf İçeriği's rows by bin, in the order they came (the API sorts by location and shelf order); a page cut inside a
    /// bin joins the next page's rows when they are appended.
    /// </summary>
    public static IReadOnlyList<BinContentsGroup> Groups(IEnumerable<BinContentsReportRow> rows) =>
        [.. rows.GroupBy(r => r.BinId).Select(g => new BinContentsGroup(g.First(), [.. g]))];

    /// <summary>A bin's heading: "3 kalem · toplam 12 Adet"; the total only when every line counts in the same unit.</summary>
    public static string GroupSummary(IReadOnlyCollection<BinContentsReportRow> rows)
    {
        var units = rows.Select(r => r.BaseUnit).Distinct(StringComparer.Ordinal).ToList();
        var count = $"{rows.Count} kalem";
        return units.Count == 1 ? $"{count} · toplam {Amount(rows.Sum(r => r.Quantity), units[0])}" : count;
    }

    /// <summary>
    /// A document's link when the user may open its screen (Ayrılanlar needs Reservations.View, Sayım Counts.View, Mal Kabul
    /// Receiving.View, Raflama Putaway.View, Transferler Transfers.View); null otherwise, so the code shows as plain text instead of leading to
    /// "yetkiniz yok" (review 15, platform M3).
    /// </summary>
    public static string? OpenableLink(string? link, ClaimsPrincipal user) => link switch
    {
        null => null,
        _ when link.StartsWith("/siparisler/", StringComparison.Ordinal) => user.HasPermission(InventoryPermissions.ReservationsView) ? link : null,
        _ when link.StartsWith("/sayim/", StringComparison.Ordinal) => user.HasPermission(InventoryPermissions.CountsView) ? link : null,
        _ when link.StartsWith("/mal-kabul/", StringComparison.Ordinal) => user.HasPermission(InventoryPermissions.ReceivingView) ? link : null,
        _ when link.StartsWith("/raflama/", StringComparison.Ordinal) => user.HasPermission(PutawayPermissions.View) ? link : null,
        _ when link.StartsWith("/transferler/", StringComparison.Ordinal) => user.HasPermission(TransferPermissions.View) ? link : null,
        _ => link,
    };

    /// <summary>The Hareket Geçmişi address of a document's movements ("Hareketleri gör" on a reservation or a count).</summary>
    public static string DocumentMovements(DocumentKind kind, string code) =>
        $"{MovementsPath}?belgeTuru={kind}&belge={Uri.EscapeDataString(code)}";

    /// <summary>
    /// Hareket Geçmişi's address for these filters. The Liste/Ayrıntılı choice is the page's own and stays out of the
    /// address (brief default 12; 16b decides in the shared component).
    /// </summary>
    public static string MovementAddress(MovementQuery query)
    {
        var filters = ExcelQuery.Of(
            ("lokasyon", query.BranchId), ("baslangic", query.From), ("bitis", query.To), ("urun", query.ProductId), ("raf", query.BinId),
            ("belgeTuru", query.DocumentKind), ("belgeNo", query.DocumentId), ("belge", query.Document), ("kullanici", query.UserId),
            ("cari", query.PartyId), ("tur", query.Kind));
        return filters is null ? MovementsPath : $"{MovementsPath}?{filters}";
    }

    /// <summary>The filters an address names; a value it cannot read is left out.</summary>
    public static MovementQuery ReadMovementAddress(IReadOnlyDictionary<string, string> address) =>
        new(
            Id(address, "lokasyon"), Day(address, "baslangic"), Day(address, "bitis"), Id(address, "urun"), Id(address, "raf"),
            Choice<DocumentKind>(address, "belgeTuru"), Id(address, "belgeNo"), Text(address, "belge"), Id(address, "kullanici"),
            Id(address, "cari"), Choice<MovementKind>(address, "tur"));

    /// <summary>Stok Durumu's (or Raf İçeriği's) address for these filters.</summary>
    public static string StockAddress(string path, StockReportQuery query)
    {
        var filters = ExcelQuery.Of(
            ("lokasyon", query.BranchId), ("urun", query.ProductId), ("ara", query.Text), ("marka", query.BrandId), ("kategori", query.CategoryId),
            ("satilabilir", query.OnlyAvailable ? true : null), ("raf", query.BinId), ("alan", query.BinKind), ("muhafaza", query.ConditionId),
            ("girisBaslangic", query.ReceiptFrom), ("girisBitis", query.ReceiptTo), ("belgesiz", query.Documentless ? true : null),
            ("harf", query.Prefix));
        return filters is null ? path : $"{path}?{filters}";
    }

    public static StockReportQuery ReadStockAddress(IReadOnlyDictionary<string, string> address) =>
        new(
            Id(address, "lokasyon"), Id(address, "urun"), Text(address, "ara"), Id(address, "marka"), Id(address, "kategori"),
            Text(address, "satilabilir") == "true", Id(address, "raf"), Choice<BinKind>(address, "alan"), Id(address, "muhafaza"),
            Day(address, "girisBaslangic"), Day(address, "girisBitis"), Text(address, "belgesiz") == "true", Text(address, "harf"));

    /// <summary>The address of one of the three sales reports (T2-11) for these filters.</summary>
    public static string SaleAddress(string path, SaleReportQuery query) => Address(
        path, query.BranchId, ("baslangic", query.From), ("bitis", query.To), ("cari", query.PartyId), ("urun", query.ProductId), ("marka", query.BrandId),
        ("kategori", query.CategoryId), ("ara", query.Text));

    public static SaleReportQuery ReadSaleAddress(IReadOnlyDictionary<string, string> address) =>
        new(
            Id(address, "lokasyon"), Day(address, "baslangic"), Day(address, "bitis"), Id(address, "cari"), Id(address, "urun"), Id(address, "marka"),
            Id(address, "kategori"), Text(address, "ara"));

    public static string IdleAddress(IdleStockQuery query) => Address(
        IdleStockPath, query.BranchId, ("gun", query.Days), ("marka", query.BrandId), ("kategori", query.CategoryId), ("ara", query.Text));

    public static IdleStockQuery ReadIdleAddress(IReadOnlyDictionary<string, string> address) =>
        new(Id(address, "lokasyon"), Whole(address, "gun"), Id(address, "marka"), Id(address, "kategori"), Text(address, "ara"));

    public static string PackagingAddress(OpenPackagingQuery query) => Address(
        OpenPackagingPath, query.BranchId, ("muhafaza", query.ConditionId), ("enAz", query.MinDays), ("marka", query.BrandId), ("kategori", query.CategoryId),
        ("ara", query.Text));

    public static OpenPackagingQuery ReadPackagingAddress(IReadOnlyDictionary<string, string> address) =>
        new(
            Id(address, "lokasyon"), Id(address, "muhafaza"), Whole(address, "enAz"), Id(address, "marka"), Id(address, "kategori"), Text(address, "ara"));

    public static string ExpiredAddress(ExpiredReservationQuery query) => Address(ExpiredReservationsPath, query.BranchId, ("cari", query.PartyId));

    public static ExpiredReservationQuery ReadExpiredAddress(IReadOnlyDictionary<string, string> address) => new(Id(address, "lokasyon"), Id(address, "cari"));

    /// <summary>Alım Önerisi's address. It always names the order, as the others name the location: the menu's address, without any filter, stays another one.</summary>
    public static string PurchaseAddress(PurchaseQuery query) =>
        $"{PurchasePath}?{ExcelQuery.Of(("ara", query.Text), ("kategori", query.CategoryId), ("hepsi", query.All ? true : null), ("siralama", query.Sort))}";

    public static PurchaseQuery ReadPurchaseAddress(IReadOnlyDictionary<string, string> address) =>
        new(Text(address, "ara"), Id(address, "kategori"), Text(address, "hepsi") == "true", Choice<PurchaseSort>(address, "siralama") ?? PurchaseSort.Suggestion);

    /// <summary>
    /// The address of a T2-11 report. It always names the location: a list whose last filter was taken away stays that list on a
    /// reload, while the menu's address, without any filter, opens with the defaults.
    /// </summary>
    private static string Address(string path, Guid? branchId, params (string Name, object? Value)[] filters) =>
        $"{path}?{ExcelQuery.Of([("lokasyon", (object?)branchId ?? EveryLocation), .. filters])}";

    /// <summary>
    /// Whether two addresses are the same page with the same filters, however each is escaped: the browser reports the
    /// address escaped ("6204%202RS"), <see cref="Uri.ToString"/> gives it unescaped, so a plain string comparison took the
    /// page's own write for a new address and loaded it twice (review 15, platform M4).
    /// </summary>
    public static bool SameAddress(string? first, string? second)
    {
        if (first is null || second is null || !Uri.TryCreate(first, UriKind.Absolute, out var a) || !Uri.TryCreate(second, UriKind.Absolute, out var b)
            || !a.AbsolutePath.Equals(b.AbsolutePath, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var x = ParseQuery(first);
        var y = ParseQuery(second);
        return x.Count == y.Count && x.All(pair => y.TryGetValue(pair.Key, out var value) && value == pair.Value);
    }

    /// <summary>The query part of an address as name-value pairs (the last one wins), names as written.</summary>
    public static IReadOnlyDictionary<string, string> ParseQuery(string uri)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var start = uri.IndexOf('?', StringComparison.Ordinal);
        if (start < 0)
        {
            return result;
        }

        var end = uri.IndexOf('#', start);
        var query = end < 0 ? uri[(start + 1)..] : uri[(start + 1)..end];
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = pair.IndexOf('=', StringComparison.Ordinal);
            var name = Uri.UnescapeDataString(equals < 0 ? pair : pair[..equals]);
            var value = equals < 0 ? string.Empty : Uri.UnescapeDataString(pair[(equals + 1)..].Replace('+', ' '));
            result[name] = value;
        }

        return result;
    }

    private static string? Text(IReadOnlyDictionary<string, string> address, string name) =>
        address.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

    private static Guid? Id(IReadOnlyDictionary<string, string> address, string name) =>
        Guid.TryParse(Text(address, name), out var id) ? id : null;

    private static decimal? Whole(IReadOnlyDictionary<string, string> address, string name) =>
        int.TryParse(Text(address, name), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static DateOnly? Day(IReadOnlyDictionary<string, string> address, string name) =>
        DateOnly.TryParseExact(Text(address, name), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    private static TEnum? Choice<TEnum>(IReadOnlyDictionary<string, string> address, string name)
        where TEnum : struct, Enum =>
        Enum.TryParse<TEnum>(Text(address, name), ignoreCase: true, out var value) && Enum.IsDefined(value) && !int.TryParse(Text(address, name), out _)
            ? value
            : null;
}

/// <summary>One bin of Raf İçeriği with its lines.</summary>
public sealed record BinContentsGroup(BinContentsReportRow First, IReadOnlyList<BinContentsReportRow> Rows);
