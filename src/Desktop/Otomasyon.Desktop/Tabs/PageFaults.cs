using System.Text;
using Microsoft.Extensions.Logging;

namespace Otomasyon.Desktop.Tabs;

/// <summary>
/// Writes down that a page failed. Blazor tells nobody but the page itself. Only the kind of the exception and the place are written: its text may quote
/// what somebody typed or read, and the log holds nothing of a page.
/// </summary>
internal static class PageFaults
{
    /// <summary>Caught by the page's boundary, which shows that instead of the screen.</summary>
    public static void Write(ILogger log, Exception exception) => log.LogError("A page failed:{Fault}", Describe(exception));

    /// <summary>Caught by nobody. Only the stack is known, and the page is dead: its scripts take nothing more from us.</summary>
    public static void WriteUnhandled(ILogger log, string stack) => log.LogError("A page failed and is dead:{Stack}", Environment.NewLine + stack);

    /// <summary>Work that nobody waited for, a page's or anybody's. Whoever it was goes on.</summary>
    public static void WriteLost(ILogger log, AggregateException lost)
    {
        foreach (var exception in lost.Flatten().InnerExceptions)
        {
            log.LogError("Work that nobody waited for failed:{Fault}", Describe(exception));
        }
    }

    private static string Describe(Exception exception)
    {
        var text = new StringBuilder();
        for (var each = exception; each is not null; each = each.InnerException)
        {
            text.AppendLine().Append(each.GetType().FullName).AppendLine().Append(each.StackTrace);
        }

        return text.ToString();
    }
}
