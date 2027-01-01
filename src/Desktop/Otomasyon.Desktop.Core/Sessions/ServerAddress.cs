using System.Diagnostics.CodeAnalysis;

namespace Otomasyon.Desktop.Core.Sessions;

/// <summary>
/// The address of the server as somebody types it. It is asked for the password and every token, so it is https; only a server on this computer
/// may go without.
/// </summary>
public static class ServerAddress
{
    /// <param name="problem">In Turkish, why the text is no address of a server.</param>
    public static bool TryRead(string? text, [NotNullWhen(true)] out Uri? address, [NotNullWhen(false)] out string? problem)
    {
        text = text?.Trim();
        address = null;
        problem = null;
        if (string.IsNullOrEmpty(text))
        {
            problem = DesktopTexts.AddressMissing;
            return false;
        }

        // By the sign and not by what Uri makes of it, to which the name in "sunucu:8443" is a scheme.
        var full = text.Contains(Uri.SchemeDelimiter, StringComparison.Ordinal) ? text : Uri.UriSchemeHttps + Uri.SchemeDelimiter + text;
        if (!Uri.TryCreate(full, UriKind.Absolute, out var uri) || uri.Host.Length == 0)
        {
            problem = DesktopTexts.NoAddress;
        }
        else if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
        {
            problem = DesktopTexts.OtherScheme;
        }
        else if (uri.Scheme == Uri.UriSchemeHttp && !uri.IsLoopback)
        {
            problem = DesktopTexts.HttpElsewhere;
        }
        else if (uri.UserInfo.Length > 0 || uri.PathAndQuery != "/" || uri.Fragment.Length > 0)
        {
            problem = DesktopTexts.MoreThanAddress;
        }
        else
        {
            address = new Uri(uri.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped));
        }

        return problem is null;
    }
}
