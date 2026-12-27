namespace Otomasyon.Web.Ui.Operations;

/// <summary>A line whose sale price is typed: of a sale or an order being written, or of an open order's "Fiyat düzenle".</summary>
public interface IPricedLine
{
    decimal? UnitPrice { get; set; }

    string Currency { get; set; }

    decimal? Rate { get; set; }

    /// <summary>The name of the unit the price is for; empty while none is known.</summary>
    string PriceUnit { get; }

    /// <summary>"Son satış" as the box shows it; null when there is none.</summary>
    string? LastPriceText { get; }
}
