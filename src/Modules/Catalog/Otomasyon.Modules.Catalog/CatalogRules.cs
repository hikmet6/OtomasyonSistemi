using System.Text.RegularExpressions;

namespace Otomasyon.Modules.Catalog;

/// <summary>Field limits and rules of a category and its attribute template.</summary>
internal static partial class CategoryRules
{
    public const int PrefixMinLength = 2;
    public const int PrefixMaxLength = 6;
    public const int MaxAttributes = 30;
    public const int MinTargetMonths = 1;
    public const int MaxTargetMonths = 120;

    [GeneratedRegex(@"^[A-Z][A-Z0-9]*$", RegexOptions.CultureInvariant)]
    public static partial Regex PrefixFormat();
}

internal static class BaseCodeRules
{
    public const int CodeLength = 60;
    public const int TextValueLength = 100;
    public const int ListCount = 500;

    /// <summary>The largest absolute number value that fits the column (precision 18, scale 4).</summary>
    public const decimal MaxNumber = 99_999_999_999_999m;
}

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

    /// <summary>The length of the card's concurrency token (the size the SQL Server rowversion it replaced had).</summary>
    public const int RowVersionLength = 8;

    /// <summary>A new concurrency token: the card writer sets one on every save.</summary>
    public static byte[] NewRowVersion() => System.Security.Cryptography.RandomNumberGenerator.GetBytes(RowVersionLength);

    /// <summary>The largest price or quantity that fits the columns (precision 18, scale 4).</summary>
    public const decimal MaxNumber = 99_999_999_999_999m;

    /// <summary>The largest unit factor that fits the column (precision 18, scale 6).</summary>
    public const decimal MaxFactor = 999_999_999_999m;

    public static string InternalCodeFor(string prefix, int number) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{prefix}-{number:D6}");
}
