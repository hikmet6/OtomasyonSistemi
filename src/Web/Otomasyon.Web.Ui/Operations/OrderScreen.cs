using MudBlazor;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Reports;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>A quantity of a product as a message says it.</summary>
public sealed record NamedQuantity(Guid ProductId, decimal Quantity, string Unit, string Name)
{
    public string Text => $"{SearchNames.Number(Quantity)} {Unit} {Name}";
}

/// <summary>What the order screens write (T2-03); the words of a document's state are <see cref="OrderTexts"/>.</summary>
public static class OrderScreen
{
    public const string Title = "Siparişler ve Ayırmalar";

    /// <summary>"Teslim tarihi geçti · 2 gün".</summary>
    public static string OverdueFor(DateOnly delivery, DateOnly today) => $"{OrderTexts.Overdue} · {Math.Max(1, today.DayNumber - delivery.DayNumber)} gün";

    /// <summary>The products of an order that wait while goods nobody has are there: "6204 ZZ (3 bekliyor, 10 serbest)".</summary>
    public static string ArrivedText(OrderDetail order) => string.Join(", ", Arrived(order)
        .Select(l => $"{l.Designation} ({SearchNames.Number(l.Waiting)} bekliyor, {SearchNames.Number(l.Free)} serbest)"));

    public static IEnumerable<OrderLine> Arrived(OrderDetail order) => order.Header.IsOpen ? order.Lines.Where(l => l.Waiting > 0 && l.Free > 0) : [];

    /// <summary>The price agreed: "120,00 TL / Koli"; empty when there is none or the user may not see it.</summary>
    public static string PriceText(OrderLine line) => line.UnitPrice is not { } price ? string.Empty
        : $"{OperationTexts.Price(price)} {OperationTexts.CurrencySymbol(line.Currency ?? OperationTexts.DefaultCurrency)} / {line.PriceUnitName ?? line.BaseUnitName}";

    /// <summary>
    /// The price agreed is in a foreign currency and has no exchange rate, and "Fiyat düzenle" can still write one: once the order is
    /// closed or cancelled its price is written nowhere any more, and the slips say what the deliveries lack.
    /// </summary>
    public static bool LacksRate(OrderListItem order, OrderLine line) => order.IsOpen && order.CancelledAt is null
        && line is { UnitPrice: not null, Rate: null } && (line.Currency ?? OperationTexts.DefaultCurrency) != OperationTexts.DefaultCurrency;

    /// <summary>
    /// One entry of the history in words: "6204 ZZ: miktar 8 → 6". Quantities are the ones before and after, in base units.
    /// </summary>
    public static string HistoryText(OrderHistoryEntry entry)
    {
        var text = entry.Kind switch
        {
            OrderEventKind.Created => "Açıldı",
            OrderEventKind.LinesAdded => $"eklendi: {Change(entry)}",
            OrderEventKind.QuantityChanged => $"miktar {Change(entry)}",
            OrderEventKind.Allocated => $"tahsis edildi: {Change(entry)}",
            // With a note nobody gave it up: the order's own goods left the shelf.
            OrderEventKind.AllocationReleased when !string.IsNullOrEmpty(entry.Note) => $"tahsis düştü: {Change(entry)}",
            OrderEventKind.AllocationReleased => $"tahsis bırakıldı: {Change(entry)}",
            OrderEventKind.AllocationTrimmed => $"tahsis stok hareketiyle azaldı: {Change(entry)}",
            OrderEventKind.Converted => "Siparişe dönüştürüldü",
            OrderEventKind.Cancelled => "İptal edildi",
            // A price of the document (T2-04, K20): the note says from what to what, and only to a user who may see prices.
            OrderEventKind.HeaderChanged when entry.ProductId is not null => entry.Note is { Length: > 0 } ? null : "fiyat değişti",
            OrderEventKind.HeaderChanged => "Bilgiler değişti",
            OrderEventKind.Reopened => "Yeniden açıldı",
            OrderEventKind.Requested => $"depodan istendi: {Change(entry)}",
            OrderEventKind.Arrived => $"depodan geldi: {Change(entry)}",
            OrderEventKind.RequestReleased => $"depodan gelmeyecek: {Change(entry)}",
            _ => "Değişti",
        };
        var product = entry.Designation ?? entry.InternalCode;
        return text is null ? $"{product}: {entry.Note}"
            : (product is null ? text : $"{product}: {text}") + (string.IsNullOrEmpty(entry.Note) ? string.Empty : $" · {entry.Note}");
    }

    /// <summary>Goods the order waits for, asked from another location (T2-08, K9).</summary>
    public const string Fetch = "Depodan getir";

    /// <summary>The press that opens the order and the request at the counter.</summary>
    public const string AskDepot = "Depodan iste";

    public const string LostCounterFetch = "Depodan isteme için yanıt gelmedi; sipariş açılmış olabilir. Siparişler ve Ayırmalar sayfasına bakın.";

    /// <summary>The counter's page (T2-08, K9), filled with what the page that leads there knows; the quantity is in the product's base unit.</summary>
    public static string FetchAddress(Guid sender, Guid product, decimal? quantity = null, Guid? customer = null) =>
        $"/depodan-getir?gonderen={sender}&urun={product}"
        + (quantity is > 0 and var some ? "&miktar=" + some.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : null)
        + (customer is { } who ? $"&musteri={who}" : null);

    /// <summary>
    /// Whether an address is one of <see cref="FetchAddress"/> that takes along all that was filled in on Stok Çıkış: the only row, with its whole
    /// quantity, and the customer. It has no price, and only the part of the quantity that is missing here.
    /// </summary>
    /// <param name="address">As the router knows it, without the slash before it.</param>
    /// <param name="lines">The rows of the form.</param>
    /// <param name="customer">The customer chosen.</param>
    /// <param name="unread">A box of the form has a text that gives no value: no address can have it.</param>
    public static bool FetchCarries(string address, IEnumerable<OperationLineModel> lines, Guid? customer, bool unread)
    {
        if (unread || address.Split('?', '#')[0] != "depodan-getir" || lines.Where(l => l.Entered).ToList() is not [{ Product: { } product, UnitPrice: null } line])
        {
            return false;
        }

        var query = ReportTexts.ParseQuery(address);
        return Id("urun") == product.ProductId
            && (line.BaseQuantity is not { } typed || Quantity() == typed)
            && (customer is null || Id("musteri") == customer);

        Guid? Id(string name) => Guid.TryParse(query.GetValueOrDefault(name), out var id) ? id : null;

        decimal? Quantity() => decimal.TryParse(
            query.GetValueOrDefault("miktar"), System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var some) ? some : null;
    }

    public const string Withdraw = "İsteği geri çek";

    public const string Give = "Teslim et";

    /// <summary>Goods of the order on their way, for a customer who waits at the counter (T2-08, K12).</summary>
    public const string TakeAndGive = "Teslim al ve teslim et";

    /// <summary>The vehicle has goods for the order: some of them may be there by now.</summary>
    public static bool IsOnTheWay(OrderFetch fetch) => fetch.Status == TransferStatus.OnTheWay && fetch.Lines.Any(l => l.Coming > 0);

    /// <summary>Where goods lie that were taken over and not given to the customer.</summary>
    public static string TakenOver(TransferOperationResult taken) => taken.ForOrder.Count > 0
        ? "Mal teslim alındı; siparişin Gidecekler'inde teslimi bekliyor."
        : "Mal teslim alındı; siparişe gereken bir şey kalmadığı için Gelenler'de.";

    /// <summary>The goods are taken over and nobody knows yet whether the customer has them: the slips say so, not the figures.</summary>
    public const string MaybeGiven = "Mal teslim alındı; müşteriye teslimin yanıtı gelmedi. Vermeden önce siparişin teslim fişlerine bakın.";

    /// <summary>The same for a user who is on another page by now.</summary>
    public const string MaybeGivenElsewhere =
        "Mal teslim alındı; müşteriye teslimin yanıtı gelmedi. Vermeden önce siparişin teslim fişlerine bakın; verilmediyse mal siparişin Gidecekler'inde bekliyor.";

    /// <summary>The delivery was refused, and a colleague gave the goods meanwhile or took them back.</summary>
    public const string NothingWaits = "Mal teslim alındı; siparişin teslim bekleyen malı kalmadı. Vermeden önce siparişin teslim fişlerine bakın.";

    /// <summary>The order took less than came: what the customer gets of the goods in the user's hands, and what stays.</summary>
    public static string GiveAndKeep(IReadOnlyList<NamedQuantity> given, IReadOnlyList<NamedQuantity> kept) =>
        $"Müşteriye {string.Join(", ", given.Select(g => g.Text))} verin; "
        + (given is [var one] && kept is [var rest] && one.ProductId == rest.ProductId
            ? $"{SearchNames.Number(rest.Quantity)} {rest.Unit}" : string.Join(", ", kept.Select(k => k.Text)))
        + " Gelenler'de.";

    /// <summary>What the order's page says of a request whose answer was lost and that was given up.</summary>
    public const string LostFetch = "Depodan getirme isteğine yanıt gelmedi; gönderilmiş olabilir. Siparişin \"Depodan gelen\" bölümüne bakın.";

    /// <summary>The same once the order's page was left, so it names the order.</summary>
    public static string LostFetchElsewhere(string code) => $"{code} · {LostFetch}";

    /// <summary>Where a request stands, in the order's words: its transfer is the sender's work until it leaves.</summary>
    public static string FetchState(OrderFetch fetch) => fetch.Status switch
    {
        TransferStatus.Preparing => fetch.AllPicked ? "Toplandı" : "Hazırlanıyor",
        TransferStatus.OnTheWay => "Yolda",
        TransferStatus.Received => fetch.Lines.Any(l => l.Arrived > 0) ? "Geldi" : "Gelmedi",
        _ => "İptal",
    };

    /// <summary>Nothing of it is picked yet, so the request can be given up (K7).</summary>
    public static bool MayWithdraw(OrderFetch fetch) => fetch is { Status: TransferStatus.Preparing, AnyPicked: false };

    /// <summary>
    /// What becomes of the goods other locations send when the order is cancelled (K7), a sentence for each request that is not
    /// over: as far as it is, it is given up, goes back to a shelf there, or arrives all the same.
    /// </summary>
    public static IEnumerable<string> AfterCancel(OrderDetail order) => order.Fetches
        .Where(f => f.Status is TransferStatus.Preparing or TransferStatus.OnTheWay)
        .Select(f => MayWithdraw(f) ? $"{f.Code} henüz toplanmadı; isteği de geri çekilir."
            : f.Status == TransferStatus.Preparing ? $"{f.Code} için toplanan mal {f.SourceBranchCode} lokasyonunda {PutBackScreen.Title} sayfasına düşer."
            : $"{f.Code} yolda; malı teslim alınınca {order.Header.BranchCode} lokasyonunun Gelenler'ine girer.");

    /// <summary>
    /// A product of a request: "6204 ZZ · 5 Adet", and what came and what still comes when that is not all of it: "(3 geldi, 1
    /// yolda)". The order may not have the product any more; its history still names it.
    /// </summary>
    public static string FetchText(OrderDetail order, OrderFetch fetch, OrderFetchLine line)
    {
        var here = order.Lines.FirstOrDefault(l => l.ProductId == line.ProductId);
        var name = here?.Designation ?? order.History.FirstOrDefault(h => h.ProductId == line.ProductId)?.Designation ?? "Ürün";
        return $"{name} · {SearchNames.Number(line.Quantity)} {here?.BaseUnitName}".TrimEnd() + (Became(fetch, line) is { } became ? $" ({became})" : string.Empty);
    }

    /// <summary>What a request brings of a product; null when the request's state says it: all of it comes, came, or was given up.</summary>
    private static string? Became(OrderFetch fetch, OrderFetchLine line)
    {
        var open = fetch.Status is TransferStatus.Preparing or TransferStatus.OnTheWay;
        if (fetch.Status == TransferStatus.Cancelled || (open ? line.Coming : line.Arrived) == line.Quantity)
        {
            return null;
        }

        var parts = new List<string>();
        if (line.Arrived > 0)
        {
            parts.Add($"{SearchNames.Number(line.Arrived)} geldi");
        }

        if (open && line.Coming > 0)
        {
            var state = fetch.Status == TransferStatus.OnTheWay ? "yolda" : fetch.AllPicked ? "toplandı" : "hazırlanıyor";
            parts.Add($"{SearchNames.Number(line.Coming)} {state}");
        }

        return parts.Count > 0 ? string.Join(", ", parts) : open ? "gelmeyecek" : "gelmedi";
    }

    /// <summary>What of the order's goods goes back to a shelf, by product (T2-09, K4); null when nothing does.</summary>
    public static string? PutBackText(OrderDetail order) => order.Lines.Any(l => l.PutBack > 0)
        ? $"{PutBackTexts.Title} mal: {string.Join(", ", order.Lines.Where(l => l.PutBack > 0).Select(l => $"{l.Designation} · {SearchNames.Number(l.PutBack)} {l.BaseUnitName}"))}."
        : null;

    public const string ReopenMessage = "Sipariş değişti; pencereyi kapatıp yeniden açın.";

    public const string ResendMessage = "Sipariş bu arada değişti. Yazdığınız satırlar duruyor; kontrol edip yeniden gönderin.";

    public const string ConvertedMessage =
        "Bu ayırma bu arada siparişe dönüştürüldü: ürünler raftan alınmaz, olan tahsis edilir, kalanı bekler. Yazdığınız satırlar duruyor; kontrol edip yeniden gönderin.";

    public const string ClosedMeanwhileMessage = "Bu belge bu arada kapandı; ürün eklenemez.";

    public const string NotReadMessage = "Sipariş bu arada değişti ama yeniden okunamadı; bir daha gönderin.";

    /// <summary>Whether a refusal says that the order is not the one the form was opened with any more.</summary>
    public static bool IsChanged(ApiResult result) => result.Fields.ContainsKey("version");

    /// <summary>
    /// A refusal as a dialog shows it: one made from the order as it was cannot be sent again (review T2-03 platform M-1), so
    /// it says to open it again; the page reads the order when the dialog closes.
    /// </summary>
    public static ApiResult ForDialog(ApiResult refusal) => IsChanged(refusal) ? ApiResult.Failed([ReopenMessage]) : refusal;

    /// <summary>"Ürün ekle" after such a refusal: the order it goes on with, and what the user is told before sending again.</summary>
    public static (OrderDetail Order, ApiResult Failure) AfterChange(OrderDetail shown, ApiResult<OrderDetail> read) =>
        read.Value is not { } now ? (shown, ApiResult.Failed([NotReadMessage]))
        : (now, ApiResult.Failed([
            !now.Header.IsOpen ? ClosedMeanwhileMessage
            : now.Header.Type != shown.Header.Type ? ConvertedMessage
            : ResendMessage]));

    /// <summary>
    /// What the document already wants of a product typed into "Ürün ekle", so lines whose answer was lost are not added
    /// twice unseen (polish round, N-1); null when it is not on it. An old Ayırma keeps no quantity: what it still holds.
    /// </summary>
    public static string? AlreadyWanted(OrderDetail order, Guid? productId)
    {
        if (order.Lines.FirstOrDefault(l => l.ProductId == productId) is not { } line || (line.Quantity ?? line.Remaining) is not (> 0 and var wanted))
        {
            return null;
        }

        return $"{(order.Header.Type == CustomerOrderType.Order ? "Siparişte" : "Ayırmada")} zaten {SearchNames.Number(wanted)} {line.BaseUnitName} var; bu miktar üstüne eklenir.";
    }

    /// <summary>The colour of a counter chip: its own only when it counts something (polish round, P-7).</summary>
    public static Color CounterColor(int? count, Color color) => count > 0 ? color : Color.Default;

    private static string Change(OrderHistoryEntry entry) => entry.Previous is { } previous
        ? $"{SearchNames.Number(previous)} → {SearchNames.Number(entry.Quantity ?? 0m)}"
        : SearchNames.Number(entry.Quantity ?? 0m);
}

/// <summary>
/// One product of "Miktarları değiştir" as the user fills it (K14): the whole quantity it should want. Below what is
/// delivered and lies ready the difference is to be put back on a shelf (T2-09), which the dialog says; less than what is
/// delivered cannot be asked.
/// </summary>
public sealed class OrderQuantityRow(OrderLine line)
{
    private readonly decimal before = OperationTexts.Plain(line.Quantity ?? 0m);

    public OrderLine Line { get; } = line;

    public decimal? Quantity { get; set; } = OperationTexts.Plain(line.Quantity ?? 0m);

    public bool Changed => Quantity is { } wanted && wanted != before;

    public const string EmptyMessage = "Miktar yazın; ürünü siparişten çıkarmak için 0.";

    public const string RemoveHelp = "0 yazarsanız ürün siparişten çıkar";

    public const string NegativeMessage = "Miktar eksi olamaz.";

    /// <summary>What the box takes at least: 0 takes the product off the order, unless some of it was delivered (P-6).</summary>
    public string Help => Line.Delivered > 0 ? $"En az {SearchNames.Number(Line.Delivered)}: teslim edilen miktar" : RemoveHelp;

    /// <summary>
    /// What is wrong with the box, shown under it: an empty one is not passed over, and a digit typed is never rewritten
    /// for a user who may only raise or only lower (review T2-03 platform M-2, M-3).
    /// </summary>
    public string? Problem(bool mayRaise, bool mayLower) =>
        Quantity is not { } wanted ? (Line.Delivered > 0 ? $"Miktar yazın; en az {SearchNames.Number(Line.Delivered)} (teslim edilen)." : EmptyMessage)
        : wanted < 0 ? NegativeMessage
        : wanted > before && !mayRaise ? OrderTexts.RaiseForbidden
        : wanted < before && !mayLower ? OrderTexts.LowerForbidden
        : wanted < before && wanted < Line.Delivered ? OrderTexts.BelowDelivered(SearchNames.Number(Line.Delivered))
        : null;

    /// <summary>
    /// What of the goods that lie ready nobody wants any more with the quantity asked, so they go to "Rafa Geri Al";
    /// nothing for a quantity that cannot be sent (below what is delivered).
    /// </summary>
    public decimal PutBack => Changed && Quantity >= Line.Delivered ? Math.Clamp(Line.Delivered + Line.Remaining - Quantity!.Value, 0m, Line.Remaining) : 0m;

    /// <summary>
    /// What of the goods that come from another location nobody waits for any more (T2-08, K7): the order's own shelf is let go
    /// first, so only as much as comes above what it would still take.
    /// </summary>
    public decimal LeftOver => Changed && Quantity >= Line.Delivered
        ? Math.Max(0m, Line.Coming - Math.Max(0m, Quantity!.Value - Line.Delivered - Line.Remaining))
        : 0m;

    /// <summary>Only the products whose quantity changed, so a quantity someone else changed meanwhile is not set back.</summary>
    public static ChangeOrderQuantitiesRequest Request(OrderDetail order, IReadOnlyList<OrderQuantityRow> rows)
    {
        var sent = Sent(rows);
        return new(null, order.Header.Version, [.. sent.Select(r => new OrderQuantity(r.Line.ProductId, r.Quantity!.Value))]);
    }

    /// <summary>The rows a send carries, in the order the API counts its line errors.</summary>
    public static IReadOnlyList<OrderQuantityRow> Sent(IReadOnlyList<OrderQuantityRow> rows) => [.. rows.Where(r => r.Changed)];
}
