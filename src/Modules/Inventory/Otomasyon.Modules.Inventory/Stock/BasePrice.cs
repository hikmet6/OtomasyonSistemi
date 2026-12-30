namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>
/// A price per base unit worked out from one agreed per another unit (ADR 0018): a box of 12 at 100 is 8,33333333 a piece.
/// It is kept with eight decimals, so times the quantity it is the money agreed again, to the kuruş for up to a million base
/// units of a line. What a person types has four at most.
/// </summary>
internal static class BasePrice
{
    /// <summary>The columns such a price is kept in are <c>decimal(22, 8)</c>.</summary>
    public const int Precision = 22;

    public const int Decimals = 8;

    /// <summary>The largest one the columns hold. A price for a tiny part of the base unit may come to more.</summary>
    public const decimal Max = 99_999_999_999_999.9999m;

    /// <summary>The price of one base unit when one entered unit of <paramref name="factor"/> base units costs <paramref name="unitPrice"/>.</summary>
    public static decimal Of(decimal unitPrice, decimal factor) => Math.Round(unitPrice / factor, Decimals, MidpointRounding.AwayFromZero);

    /// <summary>
    /// The price of a unit of <paramref name="factor"/> base units: four decimals like one that is typed, which takes the
    /// rounding of the base price out again. For the base unit itself, and for a part of it, every decimal counts.
    /// </summary>
    public static decimal InUnit(decimal basePrice, decimal factor) =>
        Math.Round(basePrice * factor, factor > 1m ? 4 : Decimals, MidpointRounding.AwayFromZero);
}
