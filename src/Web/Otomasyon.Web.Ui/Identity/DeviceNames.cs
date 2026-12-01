using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.Web.Ui.Identity;

/// <summary>Turkish wording for registered devices on the Cihazlar screen.</summary>
public static class DeviceNames
{
    /// <summary>The kinds an administrator can give a device from this screen.</summary>
    public static readonly IReadOnlyList<Channels> Kinds = [Channels.Phone, Channels.Computer];

    public static string StatusOf(DeviceStatus status) => status switch
    {
        DeviceStatus.Pending => "Onay bekliyor",
        DeviceStatus.Approved => "Onaylı",
        DeviceStatus.Revoked => "İptal edildi",
        _ => string.Empty,
    };

    /// <summary>
    /// A short guess like "iPhone · Safari" from the user agent, only to help the administrator tell
    /// devices apart. It never decides the device's kind; the administrator does.
    /// </summary>
    public static string HintFrom(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return "Bilinmeyen tarayıcı";
        }

        string? Find(params (string Marker, string Name)[] candidates) =>
            candidates.FirstOrDefault(c => userAgent.Contains(c.Marker, StringComparison.OrdinalIgnoreCase)).Name;

        var system = Find(("iPhone", "iPhone"), ("iPad", "iPad"), ("Android", "Android"), ("Windows", "Windows"), ("Macintosh", "Mac"), ("Linux", "Linux"));
        var browser = Find(("Edg/", "Edge"), ("OPR/", "Opera"), ("Firefox/", "Firefox"), ("FxiOS", "Firefox"), ("CriOS", "Chrome"),
            ("Chrome/", "Chrome"), ("Safari/", "Safari"));

        // A home-screen app on iOS sends no "Safari/" token.
        if (browser is null && system is "iPhone" or "iPad")
        {
            browser = "ana ekran uygulaması";
        }

        return string.Join(" · ", new[] { system, browser }.Where(part => part is not null)) is { Length: > 0 } hint ? hint : "Bilinmeyen tarayıcı";
    }
}
