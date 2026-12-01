using Microsoft.AspNetCore.Routing;

namespace Otomasyon.Modules.Catalog;

/// <summary>Field limits and rules of a stock card.</summary>
internal static class ProductRules
{
    public const int InternalCodeLength = 20;
    public const int DesignationLength = 100;
    public const int NameLength = 200;
    public const int NoteLength = 500;
    public const int BarcodeLength = 50;
    public const int AltCodeLength = 60;
    public const int MaxBarcodes = 20;
    public const int MaxAltCodes = 50;
    public const int MaxUnits = 10;
    public const int ListCount = 200;

    /// <summary>The largest price that fits the column (precision 18, scale 4).</summary>
    public const decimal MaxNumber = 99_999_999_999_999m;
}

internal static class ProductEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
    }
}
