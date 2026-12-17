using System.Text.RegularExpressions;

namespace Otomasyon.Modules.Identity.Contracts;

/// <summary>Which home panel a favorite belongs to (issue 16b): Favori Ekranlar or Favori Raporlar.</summary>
public enum FavoriteKind
{
    Screen = 1,
    Report = 2,
}

/// <summary>
/// A favorite of the signed-in user: the kind and the stable key of a screen of the UI's screen catalog. The server does
/// not know the catalog; a key the UI no longer has is only left out on the screen.
/// </summary>
public sealed record FavoriteItem(FavoriteKind Kind, string Key);

/// <summary>The signed-in user's favorites, in the order they were added (<c>GET /api/me/favorites</c>).</summary>
public sealed record FavoritesResponse(IReadOnlyList<FavoriteItem> Items);

/// <summary>The limits of the favorites, and their names in the address (<c>/api/me/favorites/{kind}/{key}</c>).</summary>
public static partial class FavoriteRules
{
    /// <summary>At most this many favorites of each kind.</summary>
    public const int MaxPerKind = 24;

    public const int KeyMaxLength = 60;

    public const string LimitMessage = "En çok 24 favori ekleyebilirsiniz.";

    public const string InvalidKeyMessage = "Favori anahtarı geçersiz.";

    public const string InvalidKindMessage = "Favori türü geçersiz.";

    /// <summary>A catalog key: lower-case letters, digits and hyphens (not first or last), at most 60 characters.</summary>
    public static bool IsValidKey(string? key) => key is not null && KeyPattern().IsMatch(key);

    /// <summary>The kind as written in the address: <c>screen</c> or <c>report</c>.</summary>
    public static string RouteName(FavoriteKind kind) => kind == FavoriteKind.Report ? "report" : "screen";

    /// <summary>Reads the kind of the address; only the two names, so a number or any other word is refused.</summary>
    public static bool TryParseRouteName(string? text, out FavoriteKind kind)
    {
        (var known, kind) = text switch
        {
            "screen" => (true, FavoriteKind.Screen),
            "report" => (true, FavoriteKind.Report),
            _ => (false, default),
        };
        return known;
    }

    // \z, not $: "$" would also take a key ending in a line break. A key starts and ends with a letter or digit.
    [GeneratedRegex(@"^[a-z0-9](?:[a-z0-9-]{0,58}[a-z0-9])?\z", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();
}
