using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Otomasyon.Desktop.Tabs;

/// <summary>Opens what is not ours with the computer's own program: the browser, the mail program, the telephone.</summary>
public interface IOutsidePrograms
{
    void Open(string address);
}

internal sealed class OutsidePrograms(ILogger<OutsidePrograms> log) : IOutsidePrograms
{
    public void Open(string address)
    {
        try
        {
            using var started = Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
        }
        catch (Win32Exception exception)
        {
            // Without the exception itself, whose text quotes the address: it may be a customer's.
            log.LogWarning("Windows did not open an address outside the app: error {Code}.", exception.NativeErrorCode);
        }
    }
}
