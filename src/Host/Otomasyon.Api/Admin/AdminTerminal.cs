using System.Net.Sockets;
using System.Text;

namespace Otomasyon.Api.Admin;

/// <summary>What the command reads from and writes to; tests bring their own.</summary>
internal interface IAdminTerminal
{
    TextWriter Out { get; }

    TextWriter Error { get; }

    /// <summary>What was piped in, when nobody sits at the keyboard.</summary>
    TextReader In { get; }

    /// <summary>Whether somebody sits at the keyboard.</summary>
    bool CanAsk { get; }

    /// <summary>Asks for a line without showing what is typed.</summary>
    string AskHidden(string prompt);

    /// <summary>Notes a change in the server's own log, beside the service's lines; false when there is none.</summary>
    bool WriteToJournal(string message);
}

internal sealed class AdminTerminal : IAdminTerminal
{
    private const string LogSocket = "/dev/log";

    // facility authpriv (10), severity notice (5)
    private const int Priority = (10 * 8) + 5;

    private readonly Lazy<TextReader> input = new(() => new StreamReader(Console.OpenStandardInput(), Encoding.UTF8));

    public AdminTerminal()
    {
        if (OperatingSystem.IsWindows())
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
    }

    public TextWriter Out => Console.Out;

    public TextWriter Error => Console.Error;

    public TextReader In => input.Value;

    public bool CanAsk => !Console.IsInputRedirected;

    public string AskHidden(string prompt)
    {
        // Not on the output, which may be going to a file.
        Console.Error.Write(prompt);
        var typed = new StringBuilder();
        while (Console.ReadKey(intercept: true) is { Key: not ConsoleKey.Enter } key)
        {
            if (key.Key == ConsoleKey.Backspace)
            {
                typed.Length = Math.Max(0, typed.Length - 1);
            }
            else if (!char.IsControl(key.KeyChar))
            {
                typed.Append(key.KeyChar);
            }
        }

        Console.Error.WriteLine();
        return typed.ToString();
    }

    /// <summary>Straight to the system's log socket, which journald reads: <c>journalctl -t otomasyon-admin</c>.</summary>
    public bool WriteToJournal(string message)
    {
        if (!File.Exists(LogSocket))
        {
            return false;
        }

        try
        {
            using var socket = new Socket(AddressFamily.Unix, SocketType.Dgram, ProtocolType.Unspecified);
            socket.SendTo(Encoding.UTF8.GetBytes($"<{Priority}>otomasyon-admin[{Environment.ProcessId}]: {message}"), new UnixDomainSocketEndPoint(LogSocket));
            return true;
        }
        catch (Exception)
        {
            // Whatever it is: the change stands already, and must not be reported as failed.
            return false;
        }
    }
}
