using Microsoft.AspNetCore.Components;

namespace Otomasyon.Web.Ui.Reports;

/// <summary>
/// The address of a list that keeps its filters there: tells the page's own writes from an address somebody opened (a link, the
/// menu, the browser's back), which the page reads its filters from again.
/// </summary>
/// <param name="path">The page's own address, without filters.</param>
public sealed class FilterAddress(string path)
{
    private string? written;

    /// <summary>
    /// Whether another address of this page was opened over the one it shows. The page's own write is forgotten with it, so
    /// coming back to that one is news again.
    /// </summary>
    public bool IsNews(string location)
    {
        if (ReportTexts.SameAddress(location, written) || !new Uri(location).AbsolutePath.Equals(path, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        written = null;
        return true;
    }

    /// <summary>Puts the filters into the address, in the place of what it said (no new history entry).</summary>
    public void Write(NavigationManager navigation, string address)
    {
        written = navigation.ToAbsoluteUri(address).AbsoluteUri;
        navigation.NavigateTo(written, replace: true);
    }
}
