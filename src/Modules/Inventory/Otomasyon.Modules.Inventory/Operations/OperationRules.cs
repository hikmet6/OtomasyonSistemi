using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>
/// A stock operation offered by an endpoint and a screen (issue 11); each is one movement kind. Public (with
/// <see cref="FieldRule"/>) only so the unit tests can use it as theory data; nothing outside the module uses it.
/// </summary>
public enum StockOperation
{
    /// <summary>Stok Giriş › Alış girişi.</summary>
    Entry = 1,

    /// <summary>Stok Giriş › Düzeltme girişi (sayım fazlası).</summary>
    Adjustment,

    Sale,
    Waste,
    InternalUse,

    /// <summary>Raf Taşı.</summary>
    Move,

    /// <summary>Raf Düzelt.</summary>
    Correction,

    ConditionChange,
    MarkDamaged,

    /// <summary>Hasarlıdan rafa geri al.</summary>
    Restore,

    /// <summary>Müşteri için ayır (through the reservation endpoints).</summary>
    Reserve,

    /// <summary>Teslim et: out of a reservation's Ayrılanlar balance to its customer.</summary>
    Deliver,

    /// <summary>İptal et ve rafa geri al: out of a reservation's Ayrılanlar balance back to a shelf.</summary>
    Unreserve,
}

public enum FieldRule
{
    Forbidden,
    Optional,
    Required,
}

/// <summary>Where an operation takes goods from.</summary>
internal enum SourceRule
{
    /// <summary>Nowhere: goods come in.</summary>
    None,

    /// <summary>A shelf may be named; otherwise the smart pick chooses one at the form's location.</summary>
    Pick,

    /// <summary>The shelf must be named.</summary>
    Bin,

    /// <summary>The location's Hasarlı, or the Hasarlı bin named.</summary>
    Damaged,

    /// <summary>
    /// The document's balance in the location's Gidecekler and Ayrılanlar (a delivery or a return); no bin is named, except
    /// by a delivery that takes goods straight from a shelf (T2-04, K17).
    /// </summary>
    Reserved,
}

/// <summary>Where an operation puts goods.</summary>
internal enum TargetRule
{
    /// <summary>Nowhere: goods go out.</summary>
    None,

    /// <summary>A shelf (or Gelenler) the form names.</summary>
    Bin,

    /// <summary>The source shelf itself (a condition change).</summary>
    SameBin,

    /// <summary>The location's Hasarlı, chosen by the endpoint.</summary>
    Damaged,

    /// <summary>The location's Ayrılanlar, chosen by the endpoint.</summary>
    Reserved,
}

/// <summary>One row of the endpoint table: the kind, the permission, and which fields the form must or must not carry.</summary>
internal sealed record OperationSpec(
    StockOperation Operation,
    MovementKind Kind,
    string Permission,
    FieldRule Customer,
    FieldRule Supplier,
    FieldRule Reason,
    StockReasonScope? ReasonScope,
    FieldRule Price,
    SourceRule Source,
    TargetRule Target,
    FieldRule TargetCondition,
    bool EntryFields);

/// <summary>
/// What each stock operation requires and refuses (issue 11, "Uç tablosu"), checked before anything is read. Pure; the
/// endpoint resolves reasons, the customer and the areas afterwards, and the posting checks the rest (ADR 0007).
/// The customer rule is the only switch for a counter sale without a customer (Seçilen varsayılan 2).
/// </summary>
internal static class OperationRules
{
    public const string CustomerRequiredMessage = "Müşteri seçin.";

    public const string LocationRequiredMessage = "Lokasyonu seçin.";

    public const string SourceRequiredMessage = "Kaynak rafı seçin.";

    public const string SameConditionMessage = "Yeni durum mevcut durumdan farklı olmalı.";

    public static readonly IReadOnlyList<OperationSpec> All =
    [
        new(StockOperation.Entry, MovementKind.Receipt, InventoryPermissions.StockEntryCreate,
            FieldRule.Forbidden, FieldRule.Required, FieldRule.Forbidden, null, FieldRule.Optional, SourceRule.None, TargetRule.Bin, FieldRule.Optional, true),
        new(StockOperation.Adjustment, MovementKind.CountAdjustment, InventoryPermissions.StockEntryAdjust,
            FieldRule.Forbidden, FieldRule.Forbidden, FieldRule.Required, StockReasonScope.Adjustment, FieldRule.Forbidden, SourceRule.None, TargetRule.Bin,
            FieldRule.Optional, true),
        new(StockOperation.Sale, MovementKind.Sale, InventoryPermissions.StockExitSell,
            FieldRule.Required, FieldRule.Forbidden, FieldRule.Forbidden, null, FieldRule.Optional, SourceRule.Pick, TargetRule.None, FieldRule.Forbidden, false),
        new(StockOperation.Waste, MovementKind.Waste, InventoryPermissions.StockExitWaste,
            FieldRule.Forbidden, FieldRule.Forbidden, FieldRule.Required, StockReasonScope.Waste, FieldRule.Forbidden, SourceRule.Pick, TargetRule.None,
            FieldRule.Forbidden, false),
        new(StockOperation.InternalUse, MovementKind.InternalUse, InventoryPermissions.StockExitInternalUse,
            FieldRule.Forbidden, FieldRule.Forbidden, FieldRule.Forbidden, null, FieldRule.Optional, SourceRule.Pick, TargetRule.None, FieldRule.Forbidden, false),
        new(StockOperation.Move, MovementKind.Move, InventoryPermissions.StockMoveMove,
            FieldRule.Forbidden, FieldRule.Forbidden, FieldRule.Forbidden, null, FieldRule.Forbidden, SourceRule.Pick, TargetRule.Bin, FieldRule.Forbidden, false),
        new(StockOperation.Correction, MovementKind.Correction, InventoryPermissions.StockMoveCorrect,
            FieldRule.Forbidden, FieldRule.Forbidden, FieldRule.Required, StockReasonScope.Correction, FieldRule.Forbidden, SourceRule.Bin, TargetRule.Bin,
            FieldRule.Forbidden, false),
        new(StockOperation.ConditionChange, MovementKind.ConditionChange, InventoryPermissions.StockConditionChange,
            FieldRule.Forbidden, FieldRule.Forbidden, FieldRule.Forbidden, null, FieldRule.Forbidden, SourceRule.Bin, TargetRule.SameBin, FieldRule.Required, false),
        new(StockOperation.MarkDamaged, MovementKind.MarkDamaged, InventoryPermissions.DamagedMark,
            FieldRule.Forbidden, FieldRule.Forbidden, FieldRule.Optional, StockReasonScope.Damage, FieldRule.Forbidden, SourceRule.Pick, TargetRule.Damaged,
            FieldRule.Forbidden, false),
        new(StockOperation.Restore, MovementKind.RestoreFromDamaged, InventoryPermissions.DamagedRestore,
            FieldRule.Forbidden, FieldRule.Forbidden, FieldRule.Forbidden, null, FieldRule.Forbidden, SourceRule.Damaged, TargetRule.Bin, FieldRule.Optional, false),
        new(StockOperation.Reserve, MovementKind.Reserve, InventoryPermissions.ReservationsCreate,
            FieldRule.Required, FieldRule.Forbidden, FieldRule.Forbidden, null, FieldRule.Forbidden, SourceRule.Pick, TargetRule.Reserved, FieldRule.Forbidden, false),
        new(StockOperation.Deliver, MovementKind.Deliver, InventoryPermissions.ReservationsDeliver,
            FieldRule.Required, FieldRule.Forbidden, FieldRule.Forbidden, null, FieldRule.Optional, SourceRule.Reserved, TargetRule.None, FieldRule.Forbidden, false),
        new(StockOperation.Unreserve, MovementKind.Unreserve, InventoryPermissions.ReservationsCancel,
            FieldRule.Forbidden, FieldRule.Forbidden, FieldRule.Forbidden, null, FieldRule.Forbidden, SourceRule.Reserved, TargetRule.Bin, FieldRule.Forbidden, false),
    ];

    public static OperationSpec For(StockOperation operation) => All.Single(s => s.Operation == operation);

    /// <summary>The field and message of the first broken rule of the form; null when its shape suits the operation.</summary>
    public static (string Field, string Message)? Check(OperationSpec spec, StockOperationRequest request)
    {
        var name = MovementRules.KindName(spec.Kind);
        if (request.Lines is not { Count: > 0 })
        {
            return ("lines", "En az bir satır girin.");
        }

        if (request.Lines.Count > MovementRules.MaxLines)
        {
            return ("lines", $"Bir işlemde en çok {MovementRules.MaxLines} satır olabilir.");
        }

        if (Header(spec.Customer, request.PartyId, "partyId", CustomerRequiredMessage, "Bu işlemde müşteri seçilmez.") is { } customer)
        {
            return customer;
        }

        if (Header(spec.Supplier, request.SupplierId, "supplierId", StockPosting.SupplierRequiredMessage, "Bu işlemde tedarikçi seçilmez.") is { } supplier)
        {
            return supplier;
        }

        if (Header(spec.Reason, request.ReasonId, "reasonId", "Gerekçe seçin.", $"{name} gerekçe almaz.") is { } reason)
        {
            return reason;
        }

        for (var i = 0; i < request.Lines.Count; i++)
        {
            if (CheckLine(spec, request, request.Lines[i], i, name) is { } problem)
            {
                return problem;
            }
        }

        return null;
    }

    private static (string, string)? Header(FieldRule rule, Guid? value, string field, string required, string forbidden) => rule switch
    {
        FieldRule.Required when value is null => (field, required),
        FieldRule.Forbidden when value is not null => (field, forbidden),
        _ => null,
    };

    private static (string Field, string Message)? CheckLine(OperationSpec spec, StockOperationRequest request, OperationLine? line, int index, string name)
    {
        string Field(string field) => $"lines[{index}].{field}";

        if (line is null)
        {
            return ("lines", "Boş satır gönderilemez.");
        }

        if (line.ProductId == Guid.Empty)
        {
            return (Field("productId"), "Ürünü seçin.");
        }

        switch (spec.Source)
        {
            case SourceRule.None when line.FromBinId is not null || line.FromBatchId is not null || line.FromConditionId is not null:
                return (Field("fromBinId"), $"{name} kaynak raf almaz.");
            case SourceRule.Bin when line.FromBinId is null:
                return (Field("fromBinId"), SourceRequiredMessage);
            case SourceRule.Reserved when line.FromBinId is not null && spec.Operation != StockOperation.Deliver:
                return (Field("fromBinId"), "Mal ayırmanın kendisinden alınır; raf seçilmez.");
            case SourceRule.Pick or SourceRule.Damaged or SourceRule.Reserved when line.FromBinId is null && request.BranchId is null:
                return ("branchId", LocationRequiredMessage);
        }

        switch (spec.Target)
        {
            case TargetRule.Bin when line.ToBinId is null:
                return (Field("toBinId"), "Hedef rafı seçin.");
            case TargetRule.SameBin when line.ToBinId is { } same && same != line.FromBinId:
                return (Field("toBinId"), "Muhafaza değişikliği aynı raf ya da alanda yapılır.");
            case TargetRule.None or TargetRule.Damaged or TargetRule.Reserved when line.ToBinId is not null:
                return (Field("toBinId"), $"{name} için hedef raf seçilmez.");
        }

        if (spec.TargetCondition == FieldRule.Forbidden && line.ToConditionId is not null)
        {
            return (Field("toConditionId"), $"{name} için muhafaza durumu seçilmez.");
        }

        if (spec.Operation == StockOperation.ConditionChange)
        {
            if (line.FromConditionId is null)
            {
                return (Field("fromConditionId"), "Mevcut muhafaza durumunu seçin.");
            }

            if (line.ToConditionId is null)
            {
                return (Field("toConditionId"), "Yeni muhafaza durumunu seçin.");
            }

            if (line.ToConditionId == line.FromConditionId)
            {
                return (Field("toConditionId"), SameConditionMessage);
            }
        }

        if (!spec.EntryFields && line.LotNo is not null)
        {
            return (Field("lotNo"), "Lot numarası yalnız girişte yazılır.");
        }

        if (!spec.EntryFields && line.ReceiptDate is not null)
        {
            return (Field("receiptDate"), "Giriş tarihi yalnız girişte yazılır.");
        }

        if (spec.Price == FieldRule.Forbidden && (line.UnitPrice is not null || line.Currency is not null || line.Rate is not null))
        {
            return (Field("unitPrice"), $"{name} fiyat almaz.");
        }

        return null;
    }
}
