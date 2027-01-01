using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Otomasyon.Desktop.Core.People;

namespace Otomasyon.Desktop.Tabs;

/// <summary>
/// The one address under the API that a page asks the browser for: the picture of the company's logo. It is answered with the bytes the workspace reads; every
/// other address there stays without an answer.
/// </summary>
internal static class PageLogo
{
    /// <summary>The address as <see cref="CompanyLogo"/> takes it, when this request is for a logo.</summary>
    public static string? AddressIn(string method, string uri)
    {
        var app = PageLink.App.AbsoluteUri;
        return method == "GET" && uri.StartsWith(app, StringComparison.Ordinal) && uri[app.Length..] is var address && CompanyLogo.IsAddress(address) ? address : null;
    }

    /// <summary>Answers when the picture is there. Without one it is a 404, which the page takes as it does in the browser: paper without a logo, and it says so.</summary>
    public static async void Answer(CoreWebView2WebResourceRequestedEventArgs request, CoreWebView2Environment made, Task<CompanyPicture?> reading)
    {
        var deferral = request.GetDeferral();
        var picture = await reading;
        try
        {
            request.Response = picture is null
                ? made.CreateWebResourceResponse(null, 404, "Not Found", "")
                : made.CreateWebResourceResponse(
                    new MemoryStream(picture.Content), 200, "OK", $"Content-Type: {picture.ContentType}\r\nX-Content-Type-Options: nosniff");
            deferral.Complete();
        }
        catch (Exception exception) when (exception is InvalidOperationException or COMException)
        {
            // The page was closed meanwhile.
        }
    }
}
