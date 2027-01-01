using System.Text.RegularExpressions;

namespace Otomasyon.Desktop.Logging;

/// <summary>
/// The second net under the log: nobody hands it a token, and should one come all the same, it is not written. Without regard to Turkish: to it the "I" of
/// "DEVICETOKEN" is not a large "i".
/// </summary>
internal static partial class Secrets
{
    public static string TakeOut(string text) => Named().Replace(Bearer().Replace(text, "$1***"), "$1***");

    /// <summary>Between the word and the token stands whatever a notation puts there, also what an address makes of a blank (%20).</summary>
    [GeneratedRegex(@"(\bBearer(?:%[0-9A-F]{2}|\W)+)[\w+/=.~-]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Bearer();

    /// <summary>
    /// The same, and JSON may write its quotes as \u0022. The access token is the one of "Bearer", under the name it has in the answer to the sign-in, right beside
    /// the other, or in an address. Names that only begin alike (DeviceTokenFile) are none.
    /// </summary>
    [GeneratedRegex(@"((?:device|access)_?Token(?:\\u00[0-9A-F]{2}|%[0-9A-F]{2}|\W)+)[\w+/=.~-]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Named();
}
