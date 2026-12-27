using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>The stock operations of issue 11: which form writes through which route under which permission.</summary>
public enum StockOperationKind
{
    /// <summary>Stok Giriş › Alış girişi.</summary>
    Entry,

    /// <summary>Stok Giriş › Düzeltme girişi.</summary>
    Adjustment,

    /// <summary>Stok Çıkış › Sat.</summary>
    Sale,

    /// <summary>Stok Çıkış › Fire.</summary>
    Waste,

    /// <summary>Stok Çıkış › İç kullanım.</summary>
    InternalUse,

    /// <summary>Raf Taşı.</summary>
    Move,

    /// <summary>Raf Düzelt.</summary>
    Correction,

    /// <summary>Muhafaza Değiştir.</summary>
    ConditionChange,

    /// <summary>Hasarlıya al.</summary>
    Damage,

    /// <summary>Hasarlı › Rafa geri al.</summary>
    Restore,
}

/// <summary>The route and permission of each operation, as the API maps them.</summary>
public static class StockOperationRoutes
{
    public static string Of(StockOperationKind kind) => kind switch
    {
        StockOperationKind.Entry => "api/stock/entries",
        StockOperationKind.Adjustment => "api/stock/entries/adjustments",
        StockOperationKind.Sale => "api/stock/sales",
        StockOperationKind.Waste => "api/stock/waste",
        StockOperationKind.InternalUse => "api/stock/internal-use",
        StockOperationKind.Move => "api/stock/moves",
        StockOperationKind.Correction => "api/stock/corrections",
        StockOperationKind.ConditionChange => "api/stock/condition-changes",
        StockOperationKind.Damage => "api/stock/damaged",
        StockOperationKind.Restore => "api/stock/damaged/restore",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public static string PermissionOf(StockOperationKind kind) => kind switch
    {
        StockOperationKind.Entry => InventoryPermissions.StockEntryCreate,
        StockOperationKind.Adjustment => InventoryPermissions.StockEntryAdjust,
        StockOperationKind.Sale => InventoryPermissions.StockExitSell,
        StockOperationKind.Waste => InventoryPermissions.StockExitWaste,
        StockOperationKind.InternalUse => InventoryPermissions.StockExitInternalUse,
        StockOperationKind.Move => InventoryPermissions.StockMoveMove,
        StockOperationKind.Correction => InventoryPermissions.StockMoveCorrect,
        StockOperationKind.ConditionChange => InventoryPermissions.StockConditionChange,
        StockOperationKind.Damage => InventoryPermissions.DamagedMark,
        StockOperationKind.Restore => InventoryPermissions.DamagedRestore,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}

/// <summary>
/// The stock operation API of issue 11 as the screens use it: the writes, what a form needs to know about a card, the
/// suggested shelves, the last sale price and the reason lists. Every call returns a result instead of throwing; a failed
/// write carries the field of each message and, when stock ran short, how much there is.
/// </summary>
public interface IStockOperationsClient
{
    Task<ApiResult<StockOperationResult>> PostAsync(StockOperationKind kind, StockOperationRequest request);

    Task<ApiResult<ProductStockForm>> GetFormAsync(Guid productId, CancellationToken cancellationToken = default);

    /// <summary>Where the smart pick would take the quantity from (base units) at the location.</summary>
    Task<ApiResult<IReadOnlyList<PickSuggestionInfo>>> SuggestAsync(
        Guid productId, decimal quantity, Guid branchId, CancellationToken cancellationToken = default);

    Task<ApiResult<LastSalePriceResult>> GetLastSalePriceAsync(Guid partyId, Guid productId, CancellationToken cancellationToken = default);

    /// <summary>The price of a product of a written sale or delivery as it stands, with its history (T2-04, K25).</summary>
    Task<ApiResult<SalePriceDetail>> GetSalePriceAsync(Guid movementId, Guid productId);

    /// <summary>Per product of a sale or a delivery whether the caller may write its price and whether it was corrected.</summary>
    Task<ApiResult<IReadOnlyList<SalePriceState>>> GetSalePriceStatesAsync(Guid movementId);

    /// <summary>Writes that price; the ledger stays as it is.</summary>
    Task<ApiResult<SalePriceDetail>> SetSalePriceAsync(Guid movementId, Guid productId, SetSalePriceRequest request);

    /// <summary>The reasons of a scope (every scope when null); inactive ones only for Tanımlar › Gerekçeler.</summary>
    Task<ApiResult<IReadOnlyList<StockReasonInfo>>> GetReasonsAsync(StockReasonScope? scope, bool includeInactive = false);

    Task<ApiResult<StockReasonInfo>> CreateReasonAsync(SaveStockReasonRequest request);

    Task<ApiResult<StockReasonInfo>> UpdateReasonAsync(Guid id, SaveStockReasonRequest request);
}
