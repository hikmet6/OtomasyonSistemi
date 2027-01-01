using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.Web.Ui.Identity;

/// <summary>Turkish wording for registered devices on the Cihazlar screen.</summary>
public static class DeviceNames
{
    /// <summary>The kinds an administrator can give a browser's device from this screen; the desktop app's has its own and keeps it.</summary>
    public static readonly IReadOnlyList<Channels> Kinds = [Channels.Phone, Channels.Computer];

    private const string DesktopApp = "Masaüstü uygulaması";

    /// <summary>What the desktop app calls itself: <c>Otomasyon-Masaustu/2027.101.903 (Windows 10.0.19045; MAGAZA-PC)</c>.</summary>
    private const string DesktopAgent = "Otomasyon-Masaustu/";

    /// <summary>The kind in full, where there is room for it (<see cref="ChannelNames"/> has the short one for the permission columns).</summary>
    public static string KindOf(Channels kind) => kind == Channels.DesktopApp ? DesktopApp : ChannelNames.Of(kind);

    public static string StatusOf(DeviceStatus status) => status switch
    {
        DeviceStatus.Pending => "Onay bekliyor",
        DeviceStatus.Approved => "Onaylı",
        DeviceStatus.Revoked => "İptal edildi",
        _ => string.Empty,
    };

    /// <summary>
    /// A short guess like "iPhone · Safari" from the user agent, only to help the administrator tell devices apart. It never decides the
    /// device's kind. Any client can send any user agent, so only a device the server registered as the desktop app's is called that:
    /// "Masaüstü uygulaması · MAGAZA-PC", with the name of the computer if the app gives one.
    /// </summary>
    public static string HintFrom(Channels kind, string? userAgent)
    {
        var claimsApp = userAgent?.StartsWith(DesktopAgent, StringComparison.OrdinalIgnoreCase) == true;
        if (kind == Channels.DesktopApp)
        {
            var computer = claimsApp && userAgent!.Split(';', 2) is [_, var rest] ? rest.Trim().TrimEnd(')').Trim() : string.Empty;
            return computer.Length == 0 ? DesktopApp : $"{DesktopApp} · {computer}";
        }

        if (string.IsNullOrWhiteSpace(userAgent) || claimsApp)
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
