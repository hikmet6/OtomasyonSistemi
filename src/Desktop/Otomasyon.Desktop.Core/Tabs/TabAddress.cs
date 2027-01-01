namespace Otomasyon.Desktop.Core.Tabs;

/// <summary>The addresses tabs go by: a path of the app with its query ("/hareketler?urun=5").</summary>
internal static class TabAddress
{
    public const string Home = "/";

    /// <summary>
    /// False for everything a browser would take elsewhere: a whole address, and a path it reads as another server's name, which two slashes of either
    /// kind begin and a tab or a line break between them does not hinder.
    /// </summary>
    public static bool IsInApp(string address) =>
        address.StartsWith('/') && (address.Length == 1 || address[1] is not ('/' or '\\')) && !address.Any(char.IsControl);

    /// <summary>Without the query, and the same for every way to write it.</summary>
    public static string PathOf(string address)
    {
        var end = address.AsSpan().IndexOfAny('?', '#');
        var path = (end < 0 ? address : address[..end]).TrimEnd('/');
        return path.Length == 0 ? Home : path.ToLowerInvariant();
    }

    /// <summary>
    /// The same for two addresses that one page shows. Blazor keeps the page it has built when only the id in the path is another one: the next count, or
    /// another order.
    /// </summary>
    public static string PageOf(string address) => string.Join('/', PathOf(address).Split('/').Select(part => Guid.TryParse(part, out _) ? "{id}" : part));

    public static bool HasQuery(string address) => address.Contains('?', StringComparison.Ordinal);
}
