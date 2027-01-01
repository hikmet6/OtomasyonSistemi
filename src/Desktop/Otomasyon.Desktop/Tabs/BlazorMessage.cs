using System.Globalization;
using System.Text.Json;

namespace Otomasyon.Desktop.Tabs;

/// <summary>
/// The text form of what Blazor's web view package and its page send each other: "__bwv:" and a list in JSON that begins with the kind. It is not
/// public, so a .NET update may change it. It is known here alone, and BlazorMessageTests, which talks to the real package, fails when it changes.
/// Needed for two things the package does not offer: ending a page that no longer answers (<see cref="EmptyAnswer"/>), and hearing of an exception
/// nobody caught, which it tells only to the page.
/// </summary>
internal static class BlazorMessage
{
    private const string Mark = "__bwv:";

    /// <summary>The number of the JS call this message takes to the page.</summary>
    public static long? CallIn(string message) => NumberIn(message, "BeginInvokeJS");

    /// <summary>The number of the JS call this message from the page answers.</summary>
    public static long? AnsweredIn(string message) => NumberIn(message, "EndInvokeJS");

    /// <summary>What a healthy page answers to a call that returns nothing.</summary>
    public static string EmptyAnswer(long call) =>
        Mark + JsonSerializer.Serialize(new object[] { "EndInvokeJS", call, true, string.Create(CultureInfo.InvariantCulture, $"[{call},true,null]") });

    /// <summary>Where an exception that nobody caught came from, when this message reports one: its stack. Its text stays out (<see cref="PageFaults"/>).</summary>
    public static string? UnhandledIn(string message) =>
        message.StartsWith(Begin("NotifyUnhandledException"), StringComparison.Ordinal)
            ? JsonSerializer.Deserialize<string?[]>(message.AsSpan(Mark.Length))?.ElementAtOrDefault(2) ?? "-"
            : null;

    private static long? NumberIn(string message, string kind)
    {
        var begin = Begin(kind);
        if (!message.StartsWith(begin, StringComparison.Ordinal))
        {
            return null;
        }

        // Any script in the page can send one that breaks off: the package answers for it, and the page alone fails.
        var rest = message.AsSpan(begin.Length);
        return rest.IndexOf(',') is var end and >= 0 && long.TryParse(rest[..end], CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    private static string Begin(string kind) => $"{Mark}[\"{kind}\",";
}
