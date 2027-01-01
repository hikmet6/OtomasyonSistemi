using System.Text.RegularExpressions;

namespace Otomasyon.Desktop.Core.People;

/// <summary>A picture as the server sent it.</summary>
public sealed record CompanyPicture(byte[] Content, string ContentType);

/// <summary>
/// The company's logo for the pages and the rail of one workspace. In the browser a page loads it from its address with the cookie; a web view has none, so the
/// bytes are read here in the person's session and the last ones kept in memory. Used on the UI thread.
/// </summary>
public sealed partial class CompanyLogo(HttpClient http)
{
    private string? lastAddress;
    private Task<CompanyPicture?> last = Task.FromResult<CompanyPicture?>(null);

    /// <summary>Whether this is the address of a logo and of nothing else under the API: as a page asks for it, without the slash at its beginning.</summary>
    public static bool IsAddress(string address) => LogoAddress().IsMatch(address);

    /// <summary>
    /// The address names the bytes, so they are read once, for all who ask at the same time too. Null: there is none there, or it could not be read, and the
    /// next one who asks tries again. Never throws.
    /// </summary>
    public Task<CompanyPicture?> ReadAsync(string address)
    {
        if (!IsAddress(address))
        {
            return Task.FromResult<CompanyPicture?>(null);
        }

        if (address != lastAddress || last is { IsCompleted: true, Result: null })
        {
            lastAddress = address;
            last = FetchAsync(address);
        }

        return last;
    }

    private async Task<CompanyPicture?> FetchAsync(string address)
    {
        try
        {
            using var answer = await http.GetAsync(address);
            return answer.IsSuccessStatusCode && answer.Content.Headers.ContentType?.MediaType is { } type
                ? new CompanyPicture(await answer.Content.ReadAsByteArrayAsync(), type)
                : null;
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or IOException or ObjectDisposedException)
        {
            // No connection, or the workspace was closed meanwhile.
            return null;
        }
    }

    [GeneratedRegex(@"\Aapi/company/logo/[0-9a-f]{64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex LogoAddress();
}
