using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>
/// What each movement kind may do (task 10, kind × place matrix): where it takes goods from, where it puts them, whether
/// it needs a reason, a document or a price. Pure; the posting checks the bins against it once it has read them.
/// </summary>
internal static class MovementRules
{
    public const int MaxLines = 2000;
    public const int KeyLength = 64;
    public const int ReasonLength = MovementLimits.ReasonLength;
    public const int NoteLength = 500;
    public const int LotLength = 40;
    public const decimal MaxPrice = 999_999_999.9999m;

    public const string PriceMessage = "Fiyat sıfır ya da daha büyük, en çok dört ondalıklı bir sayı olmalı.";

    public const string CostTooLargeMessage = "Fiyat temel birime çevrilince çok büyük.";

    /// <summary>Whether it is a price: a typed one has at most four decimals, one <paramref name="derived"/> per base unit those of <see cref="BasePrice"/>.</summary>
    public static bool IsPrice(decimal price, bool derived) => derived
        ? price is >= 0 and <= BasePrice.Max && decimal.Round(price, BasePrice.Decimals) == price
        : price is >= 0 and <= MaxPrice && decimal.Round(price, 4) == price;

    public const decimal MaxRate = 999_999m;

    public const string RateMessage = "Kur sıfırdan büyük, en çok altı ondalıklı bir sayı olmalı.";

    /// <summary>Whether it is an exchange rate, of a form or of a movement. That a TRY price takes none is the forms' rule alone (<c>CurrencyRules</c>).</summary>
    public static bool IsRate(decimal rate) => rate is > 0 and <= MaxRate && decimal.Round(rate, 6) == rate;

    public const string CrossBranchMessage = "Lokasyonlar arası taşıma Transfer ile yapılır.";

    public const string TransferRequiredMessage = "Transfer hareketi bir transfer belgesine bağlı olmalı.";

    public const string NotForTransferMessage = "Transferin malı yalnız transferin adımlarıyla (toplama, rafa geri alma, araç çıktı, teslim alma) hareket eder.";

    public const string OwnTransferMessage = "Mal yalnız bağlı olduğu transferle hareket eder.";

    public const string SameBranchMessage = "Transferin malı gönderenden başka bir lokasyonda teslim alınır.";

    public const string OneRouteMessage = "Bir teslim almada mal tek lokasyondan tek lokasyona geçer.";

    public const string DocumentRequiredMessage = "Ayrılanlar'daki ve Gidecekler'deki mal bir belgeye bağlı olmalı; belgeyi ya da rafı seçin.";

    private static readonly BinKind[] ShelfOrIncoming = [BinKind.Shelf, BinKind.Incoming];
    private static readonly BinKind[] DocumentAreas = [BinKind.Reserved, BinKind.Outgoing, BinKind.InTransit];

    /// <summary>The kinds of bin a kind takes goods from; empty when it takes none.</summary>
    public static IReadOnlyList<BinKind> SourceKinds(MovementKind kind) => kind switch
    {
        MovementKind.Sale or MovementKind.InternalUse or MovementKind.Move or MovementKind.Correction
            or MovementKind.MarkDamaged or MovementKind.Reserve or MovementKind.Pick => ShelfOrIncoming,
        MovementKind.Waste or MovementKind.ConditionChange => [BinKind.Shelf, BinKind.Incoming, BinKind.Damaged],
        MovementKind.RestoreFromDamaged => [BinKind.Damaged],
        MovementKind.Unreserve => [BinKind.Outgoing, BinKind.Reserved],
        MovementKind.Deliver => [BinKind.Shelf, BinKind.Incoming, BinKind.Outgoing, BinKind.Reserved],
        MovementKind.CountAdjustment => [BinKind.Shelf],
        MovementKind.ReceiptRelease or MovementKind.SupplierReturn => [BinKind.Damaged],
        // What was picked leaves from Gidecekler; surplus goods added afterwards were never picked and leave from where they lay.
        MovementKind.TransferDispatch => [BinKind.Shelf, BinKind.Incoming, BinKind.Outgoing],
        MovementKind.TransferReceipt or MovementKind.TransferReturn or MovementKind.TransferLoss => [BinKind.InTransit],
        _ => [],
    };

    /// <summary>The kinds of bin a kind puts goods into; empty when it puts none.</summary>
    public static IReadOnlyList<BinKind> TargetKinds(MovementKind kind) => kind switch
    {
        MovementKind.Receipt or MovementKind.Move or MovementKind.Correction or MovementKind.RestoreFromDamaged
            or MovementKind.Unreserve or MovementKind.TransferReturn => ShelfOrIncoming,
        MovementKind.OpeningBalance or MovementKind.CountAdjustment => [BinKind.Shelf],
        MovementKind.ConditionChange => [BinKind.Shelf, BinKind.Incoming, BinKind.Damaged],
        MovementKind.MarkDamaged => [BinKind.Damaged],
        MovementKind.Reserve => [BinKind.Reserved],
        MovementKind.Pick => [BinKind.Outgoing],
        MovementKind.GoodsReceipt or MovementKind.ReceiptRelease => [BinKind.Incoming, BinKind.Damaged],
        MovementKind.TransferDispatch => [BinKind.InTransit],
        // Into Gidecekler only for the order the transfer fetches the goods for, which the posting reads (T2-08, K5).
        MovementKind.TransferReceipt => [BinKind.Incoming, BinKind.Outgoing],
        _ => [],
    };

    public static bool RequiresReason(MovementKind kind) =>
        kind is MovementKind.Waste or MovementKind.Correction or MovementKind.CountAdjustment or MovementKind.Reversal
            or MovementKind.TransferReturn or MovementKind.TransferLoss;

    /// <summary>Whether the line makes stock out of nothing: an entry, an opening balance or a count surplus.</summary>
    public static bool CreatesStock(MovementKind kind, PostingLine line) =>
        kind is MovementKind.Receipt or MovementKind.OpeningBalance or MovementKind.GoodsReceipt
        || (kind == MovementKind.CountAdjustment && line.To is not null && line.From is null);

    /// <summary>Whether a line of the kind may carry a price: the cost of an entry or the sale price of a sale.</summary>
    public static bool TakesPrice(MovementKind kind) =>
        kind is MovementKind.Receipt or MovementKind.OpeningBalance or MovementKind.GoodsReceipt or MovementKind.Sale or MovementKind.InternalUse
            or MovementKind.Deliver;

    /// <summary>Whether the price of the kind is a purchase cost (otherwise it is a sale price).</summary>
    /// <remarks>The one rule is <see cref="MovementTexts.PriceIsPurchase"/>, which the reports read too (T2-01, K13).</remarks>
    public static bool PriceIsCost(MovementKind kind) => MovementTexts.PriceIsPurchase(kind);

    /// <summary>Whether the kind takes goods from one location to another; every other kind stays at one (T2-06, K2).</summary>
    public static bool CrossesBranches(MovementKind kind) => kind == MovementKind.TransferReceipt;

    /// <summary>The kinds only a transfer has (T2-06).</summary>
    public static bool IsTransferKind(MovementKind kind) =>
        kind is MovementKind.TransferDispatch or MovementKind.TransferReceipt or MovementKind.TransferReturn or MovementKind.TransferLoss;

    /// <summary>Whether a movement of the kind may be under a transfer (K3): its own kinds, its picking and its way back to a shelf.</summary>
    private static bool TakesTransfer(MovementKind kind) => IsTransferKind(kind) || kind is MovementKind.Pick or MovementKind.Unreserve;

    /// <summary>The areas whose balances are tied to a document (a reservation, an order, a transfer).</summary>
    public static bool HoldsDocuments(BinKind kind) => DocumentAreas.Contains(kind);

    /// <summary>The places a count may be made of: the shelves, Gelenler and Hasarlı (T2-10, K1).</summary>
    public static bool IsCounted(BinKind place) => place is BinKind.Shelf or BinKind.Incoming or BinKind.Damaged;

    /// <summary>The goods receipt kinds (T2-01): each names its receipt, and only they touch the goods held under it.</summary>
    public static bool IsReceiptKind(MovementKind kind) =>
        kind is MovementKind.GoodsReceipt or MovementKind.ReceiptRelease or MovementKind.SupplierReturn;

    /// <summary>
    /// Whether a balance in this kind of bin may carry the document for this kind: goods held in Hasarlı under a goods
    /// receipt (T2-01, K7) are written, released and returned by the receipt kinds only, and undone by a reversal.
    /// </summary>
    public static bool HoldsReceiptGoods(MovementKind kind, BinKind bin, DocumentRef document) =>
        bin == BinKind.Damaged && document.Kind == DocumentKind.GoodsReceipt && document.Id != Guid.Empty
        && (IsReceiptKind(kind) || kind == MovementKind.Reversal);

    /// <summary>
    /// What a movement does that would take goods allocated to orders (T2-03, K10): a sale and the like are a choice and are
    /// refused; waste, damage, a count shortage and a reversal record what happened, so the orders give way. A kind not
    /// named here, a later one included, is refused.
    /// </summary>
    public static AllocationPolicy PolicyFor(MovementKind kind) =>
        kind is MovementKind.Waste or MovementKind.MarkDamaged or MovementKind.CountAdjustment or MovementKind.Reversal
            ? AllocationPolicy.Trim
            : AllocationPolicy.Refuse;

    /// <summary>
    /// Whether a movement of the kind may take goods out of shelves and Gelenler together, so the posting must hold the
    /// allocation rows of its products (K9). Named are the kinds that never do: entries, moves within the two, and a
    /// transfer's goods once they left. A kind
    /// not named here, a later one included, takes the lock.
    /// </summary>
    public static bool MayLowerAvailable(MovementKind kind) =>
        kind is not (MovementKind.Receipt or MovementKind.OpeningBalance or MovementKind.GoodsReceipt or MovementKind.ReceiptRelease
            or MovementKind.SupplierReturn or MovementKind.RestoreFromDamaged or MovementKind.Unreserve
            or MovementKind.TransferReceipt or MovementKind.TransferReturn or MovementKind.TransferLoss
            or MovementKind.Move or MovementKind.Correction or MovementKind.ConditionChange);

    /// <summary>
    /// Where the smart pick looks when the source names no bin: shelves and Gelenler; the other areas only when the kind
    /// takes nothing else (back from Hasarlı) or the source names a document (out of Gidecekler and Ayrılanlar, or the
    /// goods a receipt holds in Hasarlı).
    /// </summary>
    public static IReadOnlyList<BinKind> AutoSourceKinds(MovementKind kind, DocumentRef document)
    {
        var sources = SourceKinds(kind);
        if (!document.IsNone)
        {
            return [.. sources.Where(k => HoldsDocuments(k) || HoldsReceiptGoods(kind, k, document))];
        }

        var regular = sources.Where(ShelfOrIncoming.Contains).ToList();
        return regular.Count > 0 ? regular : [.. sources.Where(k => !HoldsDocuments(k))];
    }

    /// <summary>The checks that need no database: kind, line count, quantities, sources and targets, reason, limits.</summary>
    public static PostingFailure? CheckShape(PostingRequest request)
    {
        if (!Enum.IsDefined(request.Kind) || request.Kind == MovementKind.Reversal)
        {
            return PostingFailure.Invalid("kind", "Hareket türü geçersiz.");
        }

        if (request.Lines is not { Count: > 0 and <= MaxLines })
        {
            return PostingFailure.Invalid("lines", $"Bir işlemde 1 ile {MaxLines} arası satır olmalı.");
        }

        if (request.IdempotencyKey is { } key && (string.IsNullOrWhiteSpace(key) || key.Length > KeyLength))
        {
            return PostingFailure.Invalid("idempotencyKey", $"İşlem anahtarı en çok {KeyLength} karakter olabilir.");
        }

        if (request.Reason?.Length > ReasonLength)
        {
            return PostingFailure.Invalid("reason", $"Gerekçe en çok {ReasonLength} karakter olabilir.");
        }

        if (RequiresReason(request.Kind) && string.IsNullOrWhiteSpace(request.Reason))
        {
            return PostingFailure.Invalid("reason", "Bu işlem için gerekçe yazın.");
        }

        if (request.Note?.Length > NoteLength)
        {
            return PostingFailure.Invalid("note", $"Not en çok {NoteLength} karakter olabilir.");
        }

        if (request.Kind == MovementKind.OpeningBalance && (request.Document.Kind != DocumentKind.OpeningImport || request.Document.Id == Guid.Empty))
        {
            return PostingFailure.Invalid("document", "Açılış stoğu bir açılış aktarımına bağlı olmalı.");
        }

        if (IsReceiptKind(request.Kind) && (request.Document.Kind != DocumentKind.GoodsReceipt || request.Document.Id == Guid.Empty))
        {
            return PostingFailure.Invalid("document", "Mal kabul hareketi bir mal kabul belgesine bağlı olmalı.");
        }

        var underTransfer = IsTransferKind(request.Kind) || request.Document.Kind == DocumentKind.Transfer
            || request.Lines.Any(l => l?.From?.Document.Kind == DocumentKind.Transfer || l?.To?.Document.Kind == DocumentKind.Transfer);
        if (underTransfer && CheckTransfer(request) is { } transferFailure)
        {
            return transferFailure;
        }

        for (var i = 0; i < request.Lines.Count; i++)
        {
            if (CheckLine(request.Kind, request.Lines[i], i) is { } failure)
            {
                return failure;
            }

            if (IsReceiptKind(request.Kind) && CheckReceiptLine(request.Kind, request.Document, request.Lines[i], i) is { } receiptFailure)
            {
                return receiptFailure;
            }

            if (underTransfer && CheckTransferLine(request.Kind, request.Document, request.Lines[i], i) is { } lineFailure)
            {
                return lineFailure;
            }
        }

        return null;
    }

    /// <summary>
    /// A transfer's goods move only in its own steps, in its name (T2-06, K3): no other kind touches them, a delivery least of
    /// all, and a movement of them never goes without the transfer.
    /// </summary>
    private static PostingFailure? CheckTransfer(PostingRequest request) =>
        !TakesTransfer(request.Kind) ? PostingFailure.Invalid("document", NotForTransferMessage)
        : request.Document.Kind != DocumentKind.Transfer || request.Document.Id == Guid.Empty ? PostingFailure.Invalid("document", TransferRequiredMessage)
        : null;

    /// <summary>Every side of the line that lies in a document area carries the movement's own transfer; goods from a shelf carry none.</summary>
    private static PostingFailure? CheckTransferLine(MovementKind kind, DocumentRef transfer, PostingLine line, int index)
    {
        if (line.From is { } source && source.Document != transfer
            && (SourceKinds(kind).All(HoldsDocuments) || (IsTransferKind(kind) && !source.Document.IsNone)))
        {
            return PostingFailure.Invalid(PostingFailure.LineField(index, "from"), OwnTransferMessage, index);
        }

        if (line.To is { } target && TargetKinds(kind).All(HoldsDocuments) && target.Document != transfer)
        {
            return PostingFailure.Invalid(PostingFailure.LineField(index, "to"), OwnTransferMessage, index);
        }

        return null;
    }

    /// <summary>
    /// The goods a receipt kind touches (K7, K8): the control holds goods under its own receipt only; a decision takes the
    /// goods held under its receipt and releases them without a document.
    /// </summary>
    private static PostingFailure? CheckReceiptLine(MovementKind kind, DocumentRef receipt, PostingLine line, int index)
    {
        if (line.To is { } target && !target.Document.IsNone && (kind != MovementKind.GoodsReceipt || target.Document != receipt))
        {
            return PostingFailure.Invalid(PostingFailure.LineField(index, "to"), "Mal yalnız kendi mal kabul belgesinde tutulur.", index);
        }

        if (line.From is { } source && source.Document != receipt)
        {
            return PostingFailure.Invalid(PostingFailure.LineField(index, "from"), "Karar, mal kabul belgesinde tutulan maldan verilir.", index);
        }

        return null;
    }

    /// <summary>
    /// Whether the bins a line touches suit the kind; null when they do. The difference of a count (<paramref name="ofCount"/>)
    /// passes every place that is counted, Gelenler and Hasarlı too (T2-10, K4); an adjustment without one, the shelves only.
    /// </summary>
    public static string? CheckPlaces(MovementKind kind, BinKind? from, BinKind? to, bool sameBin, bool ofCount = false)
    {
        bool Counted(BinKind place) => ofCount && kind == MovementKind.CountAdjustment && IsCounted(place);
        if (from is { } source && !SourceKinds(kind).Contains(source) && !Counted(source))
        {
            return $"{KindName(kind)} {PlaceName(source)} yapılamaz.";
        }

        if (to is { } target && !TargetKinds(kind).Contains(target) && !Counted(target))
        {
            return $"{KindName(kind)} hedefi {PlaceName(target)} olamaz.";
        }

        if (kind == MovementKind.ConditionChange)
        {
            return sameBin ? null : "Muhafaza değişikliği aynı raf ya da alanda yapılır.";
        }

        // A decision on damaged goods moves them within Hasarlı, from their receipt to no document (K8); the shape rules
        // make sure the source names the receipt and the target none.
        if (kind == MovementKind.ReceiptRelease && from == BinKind.Damaged && to == BinKind.Damaged)
        {
            return null;
        }

        return from is not null && to is not null && sameBin ? "Kaynak ve hedef aynı raf olamaz." : null;
    }

    /// <summary>
    /// Whether a balance in this kind of bin may (or must) carry this document when <paramref name="movement"/> writes it:
    /// the document areas need one; Hasarlı takes a goods receipt for the receipt kinds (<see cref="HoldsReceiptGoods"/>);
    /// the rest take none.
    /// </summary>
    public static string? CheckDocument(MovementKind movement, BinKind kind, DocumentRef document) =>
        HoldsDocuments(kind) switch
        {
            true when document.IsNone || document.Id == Guid.Empty => $"{AreaName(kind)} alanındaki mal bir belgeye bağlı olmalı.",
            false when movement == MovementKind.GoodsReceipt && kind == BinKind.Damaged && !HoldsReceiptGoods(movement, kind, document) =>
                "Mal kabulde Hasarlı'ya alınan mal, karar verilene kadar mal kabul belgesine bağlı kalır.",
            false when !document.IsNone && !HoldsReceiptGoods(movement, kind, document) => UntiedMessage,
            _ => null,
        };

    public const string UntiedMessage = "Raflardaki, Gelenler'deki ve Hasarlı'daki mal bir belgeye bağlanmaz.";

    /// <summary>The kind's name as the screens and reports say it (one list, <see cref="MovementTexts"/>).</summary>
    public static string KindName(MovementKind kind) => System.Enum.IsDefined(kind) ? MovementTexts.KindName(kind) : "Hareket";

    private static string PlaceName(BinKind kind) => kind == BinKind.Shelf ? "raftan" : $"{AreaName(kind)} alanından";

    /// <summary>A shelf has no name of its own in <see cref="MovementTexts"/>, nor has a kind that does not exist.</summary>
    private static string AreaName(BinKind kind) =>
        kind == BinKind.Shelf ? "Raf"
        : MovementTexts.AreaName(kind) is { Length: > 0 } name ? name
        : kind.ToString();

    private static PostingFailure? CheckLine(MovementKind kind, PostingLine line, int index)
    {
        string Field(string name) => PostingFailure.LineField(index, name);

        if (line is null)
        {
            return PostingFailure.Invalid("lines", "Boş satır gönderilemez.", index);
        }

        if (StockQuantityRules.Check(line.Quantity) is { } quantityProblem)
        {
            return PostingFailure.Invalid(Field("quantity"), quantityProblem, index);
        }

        var takesSource = SourceKinds(kind).Count > 0;
        var takesTarget = TargetKinds(kind).Count > 0;
        if (kind == MovementKind.CountAdjustment)
        {
            if (line.From is not null && line.To is not null)
            {
                return PostingFailure.Invalid(Field("to"), "Sayım farkı ya fazla (hedef) ya eksik (kaynak) olarak yazılır.", index);
            }

            if (line.From is null && line.To is null)
            {
                return PostingFailure.Invalid(Field("from"), "Sayım farkının rafını seçin.", index);
            }
        }
        else
        {
            if (takesSource && line.From is null)
            {
                return PostingFailure.Invalid(Field("from"), "Malın nereden alınacağını seçin.", index);
            }

            if (!takesSource && line.From is not null)
            {
                return PostingFailure.Invalid(Field("from"), $"{KindName(kind)} bir kaynak raf almaz.", index);
            }

            if (takesTarget && line.To is null)
            {
                return PostingFailure.Invalid(Field("to"), "Malın nereye konacağını seçin.", index);
            }

            if (!takesTarget && line.To is not null)
            {
                return PostingFailure.Invalid(Field("to"), $"{KindName(kind)} bir hedef raf almaz.", index);
            }
        }

        // A condition change without a source bin works on its target bin.
        if (line.From is { BranchId: null, BinId: null } && kind != MovementKind.ConditionChange)
        {
            return PostingFailure.Invalid(Field("from"), "Kaynak lokasyonu ya da rafı seçin.", index);
        }

        // A kind that takes only from the document areas (Unreserve) has nowhere to pick from without the document.
        if (line.From is { BinId: null } source && source.Document.IsNone && SourceKinds(kind).Count > 0 && AutoSourceKinds(kind, source.Document).Count == 0)
        {
            return PostingFailure.Invalid(Field("from"), DocumentRequiredMessage, index);
        }

        if (line.Batch is not null && !CreatesStock(kind, line))
        {
            return PostingFailure.Invalid(Field("batch"), "Parti bilgisi yalnızca giren mal için yazılır.", index);
        }

        if (line.Batch?.LotNo?.Trim().Length > LotLength)
        {
            return PostingFailure.Invalid(Field("lotNo"), $"Lot numarası en çok {LotLength} karakter olabilir.", index);
        }

        if (line.Price is { } price)
        {
            if (!TakesPrice(kind))
            {
                return PostingFailure.Invalid(Field("price"), $"{KindName(kind)} fiyat almaz.", index);
            }

            if (!IsPrice(price.UnitPrice, price.Derived))
            {
                return PostingFailure.Invalid(Field("price"), PriceMessage, index);
            }

            if (price.Currency is { } currency && !Currencies.All.Contains(currency.Trim().ToUpperInvariant()))
            {
                return PostingFailure.Invalid(Field("price"), $"Para birimi {string.Join(", ", Currencies.All)} olmalı.", index);
            }

            if (price.Rate is { } rate && !IsRate(rate))
            {
                return PostingFailure.Invalid(Field("price"), RateMessage, index);
            }
        }

        return null;
    }
}

/// <summary>What happens when a movement would leave less than is allocated.</summary>
internal enum AllocationPolicy
{
    /// <summary>Nothing is written, unless the user may and does override the allocation.</summary>
    Refuse,

    /// <summary>The movement is written and the orders' allocation is cut by what is missing.</summary>
    Trim,
}
