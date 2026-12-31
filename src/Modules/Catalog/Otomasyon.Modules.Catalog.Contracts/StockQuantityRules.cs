namespace Otomasyon.Modules.Catalog.Contracts;

/// <summary>
/// Stock quantities: <c>decimal(18,3)</c>, above zero, at most three decimals. A conversion to the base unit that needs
/// more decimals is refused, never rounded; a whole base unit (adet, çift, takım) takes whole numbers only. Every
/// document that asks for a quantity of a card keeps this one rule: stock, orders, transfers and quotes.
/// </summary>
public static class StockQuantityRules
{
    public const decimal Max = 999_999_999.999m;

    public const string WholeMessage = "Bu ürünün birimi kesirli miktar almaz; tam sayı girin.";

    public const string ConversionMessage = "Birim çevrimi üç ondalığı aşıyor; miktarı temel birimle girin.";

    /// <summary>Why the quantity is not a stock quantity; null when it is.</summary>
    public static string? Check(decimal quantity)
    {
        if (quantity <= 0)
        {
            return "Miktar sıfırdan büyük olmalı.";
        }

        if (quantity > Max)
        {
            return "Miktar çok büyük.";
        }

        return HasAtMostThreeDecimals(quantity) ? null : "Miktar en çok üç ondalık olabilir.";
    }

    /// <summary>The quantity in base units: <paramref name="entered"/> times <paramref name="factor"/>.</summary>
    public static (decimal Quantity, string? Problem) ToBase(decimal entered, decimal factor, bool baseAllowsFraction)
    {
        var quantity = entered * factor;
        if (!HasAtMostThreeDecimals(quantity))
        {
            return (quantity, ConversionMessage);
        }

        if (quantity > Max)
        {
            return (quantity, "Miktar çok büyük.");
        }

        if (!baseAllowsFraction && decimal.Truncate(quantity) != quantity)
        {
            return (quantity, WholeMessage);
        }

        return (quantity, null);
    }

    public static bool HasAtMostThreeDecimals(decimal quantity) => decimal.Round(quantity, 3) == quantity;
}
