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
    public const int ReasonLength = 200;
    public const int NoteLength = 500;
    public const int LotLength = 40;
    public const decimal MaxPrice = 999_999_999.9999m;

    public const string CrossBranchMessage = "Lokasyonlar arası taşıma Transfer ile yapılır.";

    public const string DocumentRequiredMessage = "Ayrılanlar alanındaki mal bir belgeye bağlı olmalı; belgeyi ya da rafı seçin.";

    private static readonly BinKind[] ShelfOrIncoming = [BinKind.Shelf, BinKind.Incoming];
    private static readonly BinKind[] DocumentAreas = [BinKind.Reserved, BinKind.Outgoing, BinKind.InTransit];

    /// <summary>The kinds of bin a kind takes goods from; empty when it takes none.</summary>
    public static IReadOnlyList<BinKind> SourceKinds(MovementKind kind) => kind switch
    {
        MovementKind.Sale or MovementKind.InternalUse or MovementKind.Move or MovementKind.Correction
            or MovementKind.MarkDamaged or MovementKind.Reserve => ShelfOrIncoming,
        MovementKind.Waste or MovementKind.ConditionChange => [BinKind.Shelf, BinKind.Incoming, BinKind.Damaged],
        MovementKind.RestoreFromDamaged => [BinKind.Damaged],
        MovementKind.Unreserve => [BinKind.Reserved],
        MovementKind.Deliver => [BinKind.Shelf, BinKind.Incoming, BinKind.Reserved],
        MovementKind.CountAdjustment => [BinKind.Shelf],
        _ => [],
    };

    /// <summary>The kinds of bin a kind puts goods into; empty when it puts none.</summary>
    public static IReadOnlyList<BinKind> TargetKinds(MovementKind kind) => kind switch
    {
        MovementKind.Receipt or MovementKind.Move or MovementKind.Correction or MovementKind.RestoreFromDamaged
            or MovementKind.Unreserve => ShelfOrIncoming,
        MovementKind.OpeningBalance or MovementKind.CountAdjustment => [BinKind.Shelf],
        MovementKind.ConditionChange => [BinKind.Shelf, BinKind.Incoming, BinKind.Damaged],
        MovementKind.MarkDamaged => [BinKind.Damaged],
        MovementKind.Reserve => [BinKind.Reserved],
        _ => [],
    };

    public static bool RequiresReason(MovementKind kind) =>
        kind is MovementKind.Waste or MovementKind.Correction or MovementKind.CountAdjustment or MovementKind.Reversal;

    /// <summary>Whether the line makes stock out of nothing: an entry, an opening balance or a count surplus.</summary>
    public static bool CreatesStock(MovementKind kind, PostingLine line) =>
        kind is MovementKind.Receipt or MovementKind.OpeningBalance || (kind == MovementKind.CountAdjustment && line.To is not null && line.From is null);

    /// <summary>Whether a line of the kind may carry a price: the cost of an entry or the sale price of a sale.</summary>
    public static bool TakesPrice(MovementKind kind) =>
        kind is MovementKind.Receipt or MovementKind.OpeningBalance or MovementKind.Sale or MovementKind.InternalUse or MovementKind.Deliver;

    /// <summary>Whether the price of the kind is a purchase cost (otherwise it is a sale price).</summary>
    public static bool PriceIsCost(MovementKind kind) => kind is MovementKind.Receipt or MovementKind.OpeningBalance;

    /// <summary>The areas whose balances are tied to a document (a reservation, an order, a transfer).</summary>
    public static bool HoldsDocuments(BinKind kind) => DocumentAreas.Contains(kind);

    /// <summary>
    /// Where the smart pick looks when the source names no bin: shelves and Gelenler; the other areas only when the kind
    /// takes nothing else (back from Hasarlı) or the source names a document (out of Ayrılanlar).
    /// </summary>
    public static IReadOnlyList<BinKind> AutoSourceKinds(MovementKind kind, DocumentRef document)
    {
        var sources = SourceKinds(kind);
        if (!document.IsNone)
        {
            return [.. sources.Where(HoldsDocuments)];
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

        for (var i = 0; i < request.Lines.Count; i++)
        {
            if (CheckLine(request.Kind, request.Lines[i], i) is { } failure)
            {
                return failure;
            }
        }

        return null;
    }

    /// <summary>Whether the bins a line touches suit the kind; null when they do.</summary>
    public static string? CheckPlaces(MovementKind kind, BinKind? from, BinKind? to, bool sameBin)
    {
        if (from is { } source && !SourceKinds(kind).Contains(source))
        {
            return $"{KindName(kind)} {PlaceName(source)} yapılamaz.";
        }

        if (to is { } target && !TargetKinds(kind).Contains(target))
        {
            return $"{KindName(kind)} hedefi {PlaceName(target)} olamaz.";
        }

        if (kind == MovementKind.ConditionChange)
        {
            return sameBin ? null : "Muhafaza değişikliği aynı raf ya da alanda yapılır.";
        }

        return from is not null && to is not null && sameBin ? "Kaynak ve hedef aynı raf olamaz." : null;
    }

    /// <summary>Whether a balance in this kind of bin may (or must) carry this document.</summary>
    public static string? CheckDocument(BinKind kind, DocumentRef document) =>
        HoldsDocuments(kind) switch
        {
            true when document.IsNone || document.Id == Guid.Empty => $"{AreaName(kind)} alanındaki mal bir belgeye bağlı olmalı.",
            false when !document.IsNone => "Raflardaki, Gelenler'deki ve Hasarlı'daki mal bir belgeye bağlanmaz.",
            _ => null,
        };

    public static string KindName(MovementKind kind) => kind switch
    {
        MovementKind.Receipt => "Stok girişi",
        MovementKind.OpeningBalance => "Açılış stoğu",
        MovementKind.Sale => "Satış",
        MovementKind.Waste => "Fire",
        MovementKind.InternalUse => "İç kullanım",
        MovementKind.Move => "Raf taşıma",
        MovementKind.Correction => "Raf düzeltme",
        MovementKind.ConditionChange => "Muhafaza değişikliği",
        MovementKind.MarkDamaged => "Hasarlıya alma",
        MovementKind.RestoreFromDamaged => "Hasarlıdan dönüş",
        MovementKind.Reserve => "Ayırma",
        MovementKind.Unreserve => "Rafa geri alma",
        MovementKind.Deliver => "Teslim",
        MovementKind.CountAdjustment => "Sayım farkı",
        MovementKind.Reversal => "Ters hareket",
        _ => "Hareket",
    };

    private static string PlaceName(BinKind kind) => kind == BinKind.Shelf ? "raftan" : $"{AreaName(kind)} alanından";

    private static string AreaName(BinKind kind) => kind switch
    {
        BinKind.Shelf => "Raf",
        BinKind.Incoming => "Gelenler",
        BinKind.Outgoing => "Gidecekler",
        BinKind.Reserved => "Ayrılanlar",
        BinKind.Damaged => "Hasarlı",
        BinKind.InTransit => "Yoldaki",
        _ => kind.ToString(),
    };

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

            if (price.UnitPrice is < 0 or > MaxPrice || decimal.Round(price.UnitPrice, 4) != price.UnitPrice)
            {
                return PostingFailure.Invalid(Field("price"), "Fiyat sıfır ya da daha büyük, en çok dört ondalıklı bir sayı olmalı.", index);
            }

            if (price.Currency is { } currency && !Currencies.All.Contains(currency.Trim().ToUpperInvariant()))
            {
                return PostingFailure.Invalid(Field("price"), $"Para birimi {string.Join(", ", Currencies.All)} olmalı.", index);
            }

            if (price.Rate is <= 0 or > 999_999m || (price.Rate is { } rate && decimal.Round(rate, 6) != rate))
            {
                return PostingFailure.Invalid(Field("price"), "Kur sıfırdan büyük, en çok altı ondalıklı bir sayı olmalı.", index);
            }
        }

        return null;
    }
}
