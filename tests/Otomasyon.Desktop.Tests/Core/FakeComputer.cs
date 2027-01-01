using Otomasyon.Desktop.Core.Sessions;

namespace Otomasyon.Desktop.Tests.Core;

/// <summary>Where the computer keeps its token, in memory and with the faults a disk can have.</summary>
internal sealed class FakeComputer : IDeviceTokenStore
{
    /// <summary>As FakeServer.Address, which is not there in every project that has this file.</summary>
    private static readonly Uri Usual = new("https://sunucu.ornek/");

    /// <summary>Those of all servers, by their addresses.</summary>
    public Dictionary<Uri, string> Tokens { get; } = [];

    /// <summary>That of the server the tests work with.</summary>
    public string? Token
    {
        get => Tokens.GetValueOrDefault(Usual);
        set => Tokens[Usual] = value!;
    }

    public bool CannotRead { get; set; }

    public bool CannotWrite { get; set; }

    /// <summary>What happens in the middle of a write.</summary>
    public Action? Writing { get; set; }

    /// <summary>Those it was read and written on.</summary>
    public List<int> Threads { get; } = [];

    public string? Read(Uri server)
    {
        Threads.Add(Environment.CurrentManagedThreadId);
        return CannotRead ? throw new IOException("okunamadı") : Tokens.GetValueOrDefault(server);
    }

    public void Write(Uri server, string token)
    {
        Threads.Add(Environment.CurrentManagedThreadId);
        Writing?.Invoke();
        Tokens[server] = CannotWrite ? throw new IOException("yazılamadı") : token;
    }

    public void Forget()
    {
        if (CannotWrite)
        {
            throw new IOException("silinemedi");
        }

        Tokens.Clear();
    }
}
