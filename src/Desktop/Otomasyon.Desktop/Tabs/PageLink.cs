namespace Otomasyon.Desktop.Tabs;

/// <summary>What becomes of an address a page wants to go to.</summary>
internal enum LinkTarget
{
    /// <summary>A screen of ours.</summary>
    App,

    /// <summary>A foreign page, a mail address or a telephone number: for the computer's own program.</summary>
    Outside,

    /// <summary>Everything else: files, scripts, blobs, addresses of other programs.</summary>
    Nowhere,
}

/// <summary>An address of a page, sorted. <see cref="Address"/> is a path with its query for a screen of ours, as everywhere in the app, else the whole address.</summary>
internal readonly record struct PageLink(LinkTarget Target, string Address)
{
    /// <summary>
    /// Where the pages live. It is no real place: every request to it is answered out of the program. A number instead of a name, so the browser
    /// does not ask for it in the network first.
    /// </summary>
    public static readonly Uri App = new("https://0.0.0.1/");

    private static readonly string[] OutsideSchemes = [Uri.UriSchemeHttps, Uri.UriSchemeHttp, Uri.UriSchemeMailto, "tel"];

    public static PageLink Of(string address) =>
        !Uri.TryCreate(address, UriKind.Absolute, out var uri) ? new(LinkTarget.Nowhere, address)
        : App.IsBaseOf(uri) ? new(LinkTarget.App, uri.PathAndQuery)
        : OutsideSchemes.Contains(uri.Scheme, StringComparer.Ordinal) ? new(LinkTarget.Outside, uri.AbsoluteUri)
        : new(LinkTarget.Nowhere, address);
}
