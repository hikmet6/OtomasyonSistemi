using System.Text.RegularExpressions;

namespace Otomasyon.Desktop.Logging;

/// <summary>
/// The second net under the log: nobody hands it a token, and should one come all the same, it is not written. Without regard to Turkish: to it the "I" of
/// "DEVICETOKEN" is not a large "i".
/// </summary>
internal static partial class Secrets
{
    public static string TakeOut(string text) => Named().Replace(Bearer().Replace(text, "$1***"), "$1***");

    [GeneratedRegex(@"(\bBearer\s+)\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Bearer();

    /// <summary>
    /// In JSON, in JSON that stands in a text once more, and as .NET writes a record. The access token is the one of "Bearer", under the name it has in the answer
    /// to the sign-in, right beside the other. Names that only begin alike (DeviceTokenFile) are none.
    /// </summary>
    [GeneratedRegex(@"(\b(?:deviceToken|accessToken)\b[""'\\]*\s*[:=]?\s*)[^\s,;}&]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Named();
}
