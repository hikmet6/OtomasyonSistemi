using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>Turkish names of the reason scopes (Tanımlar › Gerekçeler).</summary>
public static class ReasonNames
{
    public static readonly IReadOnlyList<StockReasonScope> Scopes =
    [
        StockReasonScope.Waste, StockReasonScope.Correction, StockReasonScope.Damage, StockReasonScope.Adjustment,
        StockReasonScope.Reversal, StockReasonScope.CountDifference,
    ];

    public static string Of(StockReasonScope scope) => scope switch
    {
        StockReasonScope.Waste => "Fire",
        StockReasonScope.Correction => "Raf Düzelt",
        StockReasonScope.Damage => "Hasarlıya al",
        StockReasonScope.Adjustment => "Düzeltme girişi (sayım fazlası)",
        StockReasonScope.Reversal => "Ters hareket",
        StockReasonScope.CountDifference => "Sayım farkı",
        _ => scope.ToString(),
    };
}
