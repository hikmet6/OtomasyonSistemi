namespace Otomasyon.Desktop.Core.Tabs;

/// <summary>A tab as the page in it sees it. One page at a time; the tab and its page call each other on the UI thread only.</summary>
public interface ITabFrame
{
    /// <summary>Where the page starts: a path with its query ("/hareketler?urun=5"), like every address here.</summary>
    string Address { get; }

    /// <summary>
    /// The page is built and its services are there; nothing of the page was drawn yet. A page built anew (the web view was loaded again after a
    /// crash) has a new service scope and attaches itself anew; the earlier one is forgotten.
    /// </summary>
    void Attach(ITabPage page, IServiceProvider services);

    /// <summary>
    /// The page asks before every move inside the app that it starts itself, by a link or by code (the search box moves by code), and not for the
    /// tab's own <see cref="ITabPage.GoTo"/>. False: the tab has opened the address elsewhere, the page stays where it is.
    /// </summary>
    bool Follow(string address);

    /// <summary>The page has gone to this address.</summary>
    void Went(string address);

    /// <summary>
    /// To be told before the page is loaded anew, whatever for, and after the last <see cref="Went"/> of the old one. What the web view calls itself until the
    /// new page is there is no title, and the old page is not asked any more.
    /// </summary>
    void StartsAnew();
}
