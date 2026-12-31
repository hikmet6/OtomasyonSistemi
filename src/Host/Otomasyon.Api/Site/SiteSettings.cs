using System.Diagnostics.CodeAnalysis;

namespace Otomasyon.Api.Site;

/// <summary>
/// What the server's settings file must say (T1-18): the one public address and the folder of the Data Protection keys. Read
/// before anything else, and refused in words for whoever reads the service's log; Development needs neither.
/// </summary>
internal sealed record SiteSettings(Uri Origin, DirectoryInfo Keys)
{
    public const string OriginKey = "Site:Origin";

    public const string KeysPathKey = "DataProtection:KeysPath";

    /// <summary>The address as a browser writes it in an <c>Origin</c> header.</summary>
    public string OriginText => TextOf(Origin);

    public static string TextOf(Uri origin) => $"https://{origin.IdnHost}{(origin.IsDefaultPort ? string.Empty : $":{origin.Port}")}";

    public static SiteSettings Read(IConfiguration configuration)
    {
        if (!TryReadOrigin(configuration[OriginKey], out var origin))
        {
            throw new InvalidOperationException(
                $"Otomasyon başlatılmadı: {OriginKey} (Site__Origin) sitenin https adresi olmalı, yolu olmadan. Örnek: https://stok.example.com.tr");
        }

        return new SiteSettings(origin, ReadKeysPath(configuration[KeysPathKey]));
    }

    public static bool TryReadOrigin(string? text, [NotNullWhen(true)] out Uri? origin) =>
        Uri.TryCreate(text, UriKind.Absolute, out origin)
        && origin.Scheme == Uri.UriSchemeHttps
        && origin.PathAndQuery == "/"
        && origin.Fragment.Length == 0
        && origin.UserInfo.Length == 0;

    /// <summary>
    /// The folder is not made here: one that is missing is most likely a wrong path, and new keys in it would sign everybody out
    /// and make every registered device unknown.
    /// </summary>
    private static DirectoryInfo ReadKeysPath(string? path)
    {
        const string setting = $"{KeysPathKey} (DataProtection__KeysPath)";
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
        {
            throw new InvalidOperationException(
                $"Otomasyon başlatılmadı: {setting} oturum anahtarlarının klasörü olmalı, tam yoluyla. Örnek: /var/lib/otomasyon/keys");
        }

        if (!Directory.Exists(path))
        {
            throw new InvalidOperationException($"Otomasyon başlatılmadı: {setting} klasörü yok: {path}");
        }

        try
        {
            using var probe = new FileStream(
                Path.Combine(path, $".yazma-denemesi-{Guid.NewGuid():N}"), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Otomasyon başlatılmadı: {setting} klasörüne yazılamıyor: {path}", exception);
        }

        return new DirectoryInfo(path);
    }
}
