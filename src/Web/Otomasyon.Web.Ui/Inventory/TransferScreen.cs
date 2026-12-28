using Otomasyon.Modules.Inventory.Contracts;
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

    public const string Cancel = "Transferi iptal et";

    public const string Resend = "Yeniden gönder";

    /// <summary>What a window says while its request's answer is unknown.</summary>
    public const string Lost = "Yanıt gelmedi; işlem kaydedilmiş olabilir. \"Yeniden gönder\" onayladığınız işlemi aynen gönderir, iki kez yazılmaz.";

    public static string StatusName(TransferStatus status) => status switch
    {
        TransferStatus.Preparing => "Hazırlanıyor",
        TransferStatus.OnTheWay => "Yolda",
        TransferStatus.Received => "Teslim alındı",
        _ => "İptal edildi",
    };

    /// <summary>From where to where, as every transfer screen writes it.</summary>
    public static string Route(string source, string target) => $"{source} → {target}";

    /// <summary>A product less of which leaves than was asked for (K12).</summary>
    public static string Shortfall(TransferLineInfo line) =>
        $"{line.Designation}: istenen {SearchNames.Number(line.Quantity)}, gidecek {SearchNames.Number(line.InOutgoing ?? 0)} {line.BaseUnitName}";
}

/// <summary>What the transfer screens decide by themselves (T2-06), apart from the pages so it can be tested.</summary>
public static class TransferScreen
{
    /// <summary>
    /// Whether a live signal concerns this transfer's screen: it names it, or it names none, as one merged from two transfers
    /// does, and touches one of its two locations.
    /// </summary>
    public static bool Concerns(LiveSignal signal, Guid id, TransferDetail? shown) => signal.DocumentId == id
        || ((signal.Wide || signal.DocumentId is null)
            && (LiveMatch.Concerns(signal, shown?.Header.SourceBranchId) || LiveMatch.Concerns(signal, shown?.Header.TargetBranchId)));

    /// <summary>Some of it came and some is still on the way (K6: nothing stores it).</summary>
    public static bool IsShort(TransferDetail transfer) =>
        transfer.Header.Status == TransferStatus.OnTheWay && transfer.Lines.Any(l => l.Received > 0) && transfer.Lines.Any(l => l.OnTheWay > 0);

    /// <summary>Goods wait in Gidecekler that the caller may send or take back.</summary>
    public static bool MaySend(TransferDetail transfer) =>
        transfer is { CanSend: true, Header.Status: TransferStatus.Preparing } && transfer.Goods.Any(g => g.InOutgoing > 0);

    public static bool MayReceive(TransferDetail transfer) =>
        transfer is { CanReceive: true, Header.Status: TransferStatus.OnTheWay } && transfer.Goods.Any(g => g.OnTheWay > 0);

    /// <summary>A pick list can be opened: none is open and something of what was asked for is not picked yet (K10).</summary>
    public static bool MayPick(TransferDetail transfer) =>
        transfer is { CanSend: true, Header.Status: TransferStatus.Preparing, OpenPickList: null } && transfer.Lines.Any(l => l.Quantity > (l.InOutgoing ?? 0));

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

    /// <summary>
    /// Whether the transfer shows that a sent "Teslim al" was written: since <paramref name="before"/> exactly these goods came.
    /// When someone else took goods over meanwhile the figures say nothing certain, and the request is sent again instead: the
    /// server knows its key.
    /// </summary>
    public static bool Shows(ReceiveTransferRequest sent, TransferDetail before, TransferDetail now) =>
        now.Goods.Concat(before.Goods).Select(g => (g.ProductId, g.ConditionId)).Distinct().All(g =>
            Came(now, g) - Came(before, g) == sent.Lines!.Where(l => (l.ProductId, l.ConditionId) == g).Sum(l => l.Quantity));

    /// <summary>Whether the transfer shows that a sent "Rafa geri al" was written: exactly these goods left Gidecekler, and no vehicle took them.</summary>
    public static bool Shows(ReturnTransferRequest sent, TransferDetail before, TransferDetail now) =>
        now.Header.Status == TransferStatus.Preparing
        && before.Lines.All(l => (l.InOutgoing ?? 0) - (now.Lines.FirstOrDefault(n => n.ProductId == l.ProductId)?.InOutgoing ?? 0)
            == sent.Lines!.Where(s => s.ProductId == l.ProductId).Sum(s => s.Quantity));

    private static decimal Came(TransferDetail transfer, (Guid ProductId, Guid ConditionId) goods) =>
        transfer.Goods.Where(g => (g.ProductId, g.ConditionId) == goods).Sum(g => g.Received);
}
