using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>Turkish texts of the transfer screens (T2-06).</summary>
public static class TransferTexts
{
    public const string Title = "Transferler";

    public const string Dispatch = "Araç çıktı";

    public const string Receive = "Teslim al";

    public const string Return = "Rafa geri al";

    public const string Keep = "Gönderende kalmış";

    public const string Lose = "Kayıp yaz";

    /// <summary>Goods in Gelenler that belong elsewhere, from the page that lists them (K19).</summary>
    public const string SendIncoming = "Depoya gönder";

    /// <summary>The same from the form of a new transfer, which may go to any location.</summary>
    public const string FromIncoming = "Gelenler'den gönder";

    /// <summary>What is said of a sending whose answer was lost and that was given up, or whose page was left.</summary>
    public const string LostSending = "Depoya gönderme için yanıt gelmedi; kaydedilmiş olabilir. Transferler sayfasına bakın.";

    /// <summary>The same of a transfer's opening.</summary>
    public const string LostOpening = "Transfer için yanıt gelmedi; açılmış olabilir. Transferler sayfasına bakın.";

    public static string RefusedElsewhere(string step, string reason) => $"{step} kaydedilmedi: {reason}";

    public const string ReportSurplus = "Fazla mal bildir";

    public const string AddSurplus = "Sevke ekle";

    public const string RejectSurplus = "Reddet";

    public static string SurplusState(TransferSurplusState state) => state switch
    {
        TransferSurplusState.Open => "Karar bekliyor",
        TransferSurplusState.Added => "Sevke eklendi",
        _ => "Reddedildi",
    };

    /// <summary>Beside picked goods whose order was cancelled (T2-08, K7): they are not sent any more.</summary>
    public const string OrderCancelled = "Sipariş iptal edildi: malı rafa geri alın";

    /// <summary>
    /// What the sender does with goods that wait there for an order that is over (T2-08): a cancelled one's go back to a shelf, a
    /// delivered one's need not be sent. Null while the order takes them, and for a transfer without one.
    /// </summary>
    public static string? OrderOver(TransferOrder? order) => order switch
    {
        { IsCancelled: true } => OrderCancelled,
        { IsClosed: true, AnyPicked: true } => "Sipariş teslim edildi; bu mal artık beklenmiyor: gönderirseniz mağazanın Gelenler'ine girer",
        { IsClosed: true } => "Sipariş teslim edildi; bu mal artık beklenmiyor: transferi iptal edin",
        _ => null,
    };

    /// <summary>The order a transfer fetches goods for, as its pages and its pick list's head it.</summary>
    public const string Order = "Müşteri siparişi";

    /// <summary>Where the goods of "Teslim al" go (T2-08, K5): to the order as far as it waits for them, and to Gelenler when there is none or it is over.</summary>
    public static string Arrival(TransferItem transfer) => transfer.Order switch
    {
        null => $"mal {transfer.TargetBranchCode} lokasyonunun Gelenler'ine girer.",
        { IsCancelled: false, IsClosed: false } order =>
            $"siparişin ({order.Code}) beklediği kadarı {transfer.TargetBranchCode} lokasyonunun Gidecekler'ine, kalanı Gelenler'ine girer.",
        var over => $"sipariş ({over.Code}) {(over.IsCancelled ? "iptal edildi" : "kapandı")}, gelen malın hepsi {transfer.TargetBranchCode} lokasyonunun Gelenler'ine girer.",
    };

    /// <summary>What a closed transfer says when nothing of it arrived; its table says where the goods are (K6).</summary>
    public const string NothingArrived = "Gönderilen malın hiçbiri teslim alınmadı: gönderende kaldı ya da kayıp yazıldı.";

    public const string Cancel = "Transferi iptal et";

    /// <summary>Beside the state of a transfer some goods of which did not come (<see cref="TransferItem.HasMissing"/>).</summary>
    public const string Missing = "Eksik var";

    public const string Resend = "Yeniden gönder";

    public const string PrintSlip = "Sevk fişini yazdır";

    /// <summary>The A4 page of a dispatch slip.</summary>
    public static string SlipAddress(Guid transferId, Guid slipId) => $"/transferler/{transferId}/sevk-fisi/{slipId}/yazdir";

    /// <summary>What is said of a written step, with the number of the slip it wrote.</summary>
    public static string WithSlip(string said, DispatchSlipItem? slip) => slip is null ? said : $"{said} Sevk fişi: {slip.Code}.";

    /// <summary>What a window says while its request's answer is unknown.</summary>
    public const string Lost = "Yanıt gelmedi; işlem kaydedilmiş olabilir. \"Yeniden gönder\" onayladığınız işlemi aynen gönderir, iki kez yazılmaz.";

    /// <summary>What it says besides when the transfer's figures moved meanwhile, by this request or by another step.</summary>
    public const string Moved = "Miktarlar değişti; yeniden gönderince önceki işleminiz yazıldıysa iki kez yazılmaz.";

    /// <summary>What is said of a refused step whose window is gone, because the user went to another page meanwhile.</summary>
    public static string RefusedElsewhere(string code, string step, string reason) => $"{code} · {step} kaydedilmedi: {reason}";

    /// <summary>The same for a step whose answer was lost.</summary>
    public static string LostElsewhere(string code, string step) => $"{code} · {step} için yanıt gelmedi; kaydedilmiş olabilir. Transferi açıp bakın.";

    /// <summary>The window of "Araç çıktı" once the transfer is not being prepared any more.</summary>
    public static string NotPreparing(TransferStatus status) => $"Transfer artık hazırlanmıyor: {StatusName(status)}.";

    public static string StatusName(TransferStatus status) => status switch
    {
        TransferStatus.Preparing => "Hazırlanıyor",
        TransferStatus.OnTheWay => "Yolda",
        TransferStatus.Received => "Teslim alındı",
        _ => "İptal edildi",
    };

    /// <summary>A movement of the transfer as its own page names it.</summary>
    public static string StepName(MovementKind kind) => kind switch
    {
        MovementKind.TransferDispatch => Dispatch,
        MovementKind.TransferReceipt => "Teslim alındı",
        MovementKind.TransferReturn => Keep,
        MovementKind.TransferLoss => "Kayıp",
        _ => MovementTexts.KindName(kind),
    };

    /// <summary>From where to where, as every transfer screen writes it.</summary>
    public static string Route(string source, string target) => $"{source} → {target}";

    /// <summary>A product less of which leaves than was asked for (K12).</summary>
    public static string Shortfall(TransferLineInfo line) =>
        $"{line.Designation}: istenen {SearchNames.Number(line.Quantity)}, gidecek {SearchNames.Number(line.InOutgoing ?? 0)} {line.BaseUnitName}";
}

/// <summary>Goods to send on from Gelenler, with how the window names them.</summary>
public sealed record GoodsToSend(TransferIncomingLine Line, string Text);

/// <summary>What the transfer screens decide by themselves (T2-06), apart from the pages so it can be tested.</summary>
public static class TransferScreen
{
    /// <summary>
    /// Whether a live signal concerns this transfer's screen: it names it, or it names none, as one merged from two transfers
    /// does, and touches one of its two locations. The orders and the pick lists concern only a transfer that fetches goods for
    /// an order (T2-08): that order, or a signal that names none.
    /// </summary>
    public static bool Concerns(LiveSignal signal, Guid id, TransferDetail? shown)
    {
        var order = shown?.Header.Order;
        if (signal.Topic != LiveTopic.Transfers && order is null)
        {
            return false;
        }

        return signal.DocumentId == id || (order is not null && signal.DocumentId == order.Id)
            || ((signal.Wide || signal.DocumentId is null)
                && (LiveMatch.Concerns(signal, shown?.Header.SourceBranchId) || LiveMatch.Concerns(signal, shown?.Header.TargetBranchId)));
    }

    /// <summary>What still waits at the sender belongs to an order that was cancelled: the vehicle does not take it (T2-08, K7).</summary>
    public static bool IsOrderCancelled(TransferItem transfer) => transfer is { Status: TransferStatus.Preparing, Order.IsCancelled: true };

    /// <summary>What <see cref="TransferTexts.OrderOver"/> says of a transfer that has not left; null when there is nothing to say.</summary>
    public static string? OrderOver(TransferItem transfer) =>
        transfer.Status == TransferStatus.Preparing ? TransferTexts.OrderOver(transfer.Order) : null;

    /// <summary>Goods are still to be picked, sent or taken over: how urgent they are says something.</summary>
    public static bool IsOpen(TransferItem transfer) => transfer.Status is TransferStatus.Preparing or TransferStatus.OnTheWay;

    /// <summary>Where goods sent on from a location most likely go: to the only other warehouse, or to the only other location.</summary>
    public static Guid? DefaultTarget(IReadOnlyList<BranchInfo> places, Guid source)
    {
        var others = places.Where(b => b.Id != source).ToList();
        return others.Where(b => b.Type == BranchType.Warehouse).ToList() is [var warehouse] ? warehouse.Id
            : others is [var only] ? only.Id
            : null;
    }


    /// <summary>Goods wait in Gidecekler that the caller may send or take back.</summary>
    public static bool MaySend(TransferDetail transfer) =>
        transfer is { CanSend: true, Header.Status: TransferStatus.Preparing } && transfer.Goods.Any(g => g.InOutgoing > 0);

    public static bool MayReceive(TransferDetail transfer) =>
        transfer is { CanReceive: true, Header.Status: TransferStatus.OnTheWay } && transfer.Goods.Any(g => g.OnTheWay > 0);

    /// <summary>Goods are on the way that the caller may decide on: they stayed at the sender, or are lost (K17).</summary>
    public static bool MayResolve(TransferDetail transfer) =>
        transfer is { CanResolve: true, Header.Status: TransferStatus.OnTheWay } && transfer.Goods.Any(g => g.OnTheWay > 0);

    /// <summary>Goods nobody sent can be reported: a vehicle arrived, or is about to (K18).</summary>
    public static bool MayReport(TransferDetail transfer) =>
        transfer is { CanReceive: true, Header.Status: TransferStatus.OnTheWay or TransferStatus.Received };

    /// <summary>What was picked of a product: what lies in Gidecekler and what left, but for surplus goods, which were never picked.</summary>
    public static decimal Picked(TransferLineInfo line) => (line.InOutgoing ?? 0) + line.Sent - line.Added;

    /// <summary>The transfer is closed and none of what was sent arrived.</summary>
    public static bool NothingArrived(TransferDetail transfer) =>
        transfer.Header.Status == TransferStatus.Received && transfer.Lines.All(l => l.Received == 0);

    /// <summary>
    /// A pick list can be opened: none is open and something of what was asked for is not picked yet (K10). A transfer that
    /// fetches goods for an order is picked as far as it has them set aside (T2-08): what was cut from it nobody can pick.
    /// </summary>
    public static bool MayPick(TransferDetail transfer) =>
        transfer is { CanPick: true, Header.Status: TransferStatus.Preparing, OpenPickList: null }
        && transfer.Lines.Any(l => transfer.Header.Order is null ? l.Quantity > (l.InOutgoing ?? 0) : l.Allocated > 0);

    /// <summary>What "Araç çıktı" sends: everything the screen shows in Gidecekler (K8).</summary>
    public static IReadOnlyList<TransferGoodsLine> Leaving(TransferDetail transfer) =>
        [.. transfer.Goods.Where(g => g.InOutgoing > 0).Select(g => new TransferGoodsLine(g.ProductId, g.ConditionId, g.InOutgoing!.Value))];

    /// <summary>The products less of which leaves than was asked for.</summary>
    public static IReadOnlyList<TransferLineInfo> Shortfalls(TransferDetail transfer) => [.. transfer.Lines.Where(l => (l.InOutgoing ?? 0) < l.Quantity)];

    /// <summary>
    /// Whether the transfer shows that a sent "Araç çıktı" was written: it left with exactly these goods. The vehicle leaves
    /// once, so whoever pressed it, what was asked for is done.
    /// </summary>
    public static bool Shows(DispatchTransferRequest sent, TransferDetail now) =>
        now.Header.Status is TransferStatus.OnTheWay or TransferStatus.Received
        && now.Goods.Where(g => g.Sent > 0).Select(g => new TransferGoodsLine(g.ProductId, g.ConditionId, g.Sent)).ToHashSet().SetEquals(sent.Lines!);

    /// <summary>Whether goods moved between two reads of a transfer, by whoever's step.</summary>
    public static bool Moved(TransferDetail before, TransferDetail now) => !before.Goods.ToHashSet().SetEquals(now.Goods);
}
