using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Otomasyon.Desktop.Tabs;

/// <summary>
/// The program's log as the pages get it, without Blazor's own lines: they quote the text of an exception and the address with what was searched for. The
/// tabs write down the same faults without them (<see cref="PageFaults"/>). A filter would not do, as the program has finished its log before the pages get it.
/// </summary>
internal sealed class PageLog(ILoggerFactory program) : ILoggerFactory
{
    public ILogger CreateLogger(string categoryName) =>
        categoryName.StartsWith("Microsoft.AspNetCore.Components", StringComparison.Ordinal) ? NullLogger.Instance : program.CreateLogger(categoryName);

    public void AddProvider(ILoggerProvider provider) => program.AddProvider(provider);

    /// <summary>The pages of one person end, the program's log goes on.</summary>
    public void Dispose()
    {
    }
}
