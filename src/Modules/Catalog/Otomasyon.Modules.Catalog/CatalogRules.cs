using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Writing;

namespace Otomasyon.Modules.Catalog;

/// <summary>Field limits and rules of a category and its attribute template.</summary>
internal static partial class CategoryRules
{
    public const int PrefixMinLength = 2;
    public const int PrefixMaxLength = 6;
    public const int MaxAttributes = 30;

    [GeneratedRegex(@"^[A-Z][A-Z0-9]*$", RegexOptions.CultureInvariant)]
    public static partial Regex PrefixFormat();
}

internal static class BaseCodeRules
{
    public const int CodeLength = 60;
    public const int TextValueLength = 100;
    public const int ListCount = CatalogLists.BaseCodes;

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
    public const int ListCount = CatalogLists.Products;

    /// <summary>The length of the card's concurrency token (the size the SQL Server rowversion it replaced had).</summary>
    public const int RowVersionLength = 8;

    /// <summary>A new concurrency token: the card writer sets one on every save.</summary>
    public static byte[] NewRowVersion() => RandomNumberGenerator.GetBytes(RowVersionLength);

    /// <summary>The largest price or quantity that fits the columns (precision 18, scale 4).</summary>
    public const decimal MaxNumber = 99_999_999_999_999m;

    /// <summary>The largest unit factor that fits the column (precision 18, scale 6).</summary>
    public const decimal MaxFactor = 999_999_999_999m;

    public static string InternalCodeFor(string prefix, int number) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{prefix}-{number:D6}");

    /// <summary>The longest key a form may bring.</summary>
    public const int KeyLength = 64;

    /// <summary>A new card may come without a key; one that is there is as long as the other forms'.</summary>
    public static WriteError? CheckKey(string? key) =>
        key is null ? null
        : string.IsNullOrWhiteSpace(key) ? WriteError.Invalid("idempotencyKey", "İşlem anahtarı gerekli.")
        : key.Length > KeyLength ? WriteError.Invalid("idempotencyKey", $"İşlem anahtarı en çok {KeyLength} karakter olabilir.")
        : null;

    /// <summary>
    /// The id of the card a form makes, from its key, so the primary key refuses the same form a second time. These ids are stored: the
    /// format may never change (ADR 0009).
    /// </summary>
    public static Guid IdOf(Guid companyId, string key) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"product:{companyId:D}:{key}")).AsSpan(0, 16));
}
