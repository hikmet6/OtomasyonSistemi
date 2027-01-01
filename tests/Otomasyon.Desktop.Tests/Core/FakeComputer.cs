using Otomasyon.Desktop.Core.Sessions;

namespace Otomasyon.Desktop.Tests.Core;

/// <summary>Where the computer keeps its token, in memory and with the faults a disk can have.</summary>
internal sealed class FakeComputer : IDeviceTokenStore
{
    public string? Token { get; set; }

    public bool CannotRead { get; set; }

    public bool CannotWrite { get; set; }

    /// <summary>What happens in the middle of a write.</summary>
    public Action? Writing { get; set; }

    /// <summary>Those it was read and written on.</summary>
    public List<int> Threads { get; } = [];

    public string? Read()
    {
        Threads.Add(Environment.CurrentManagedThreadId);
        return CannotRead ? throw new IOException("okunamadı") : Token;
    }

    public void Write(string token)
    {
        Threads.Add(Environment.CurrentManagedThreadId);
        Writing?.Invoke();
        Token = CannotWrite ? throw new IOException("yazılamadı") : token;
    }

    public void Forget() => Token = CannotWrite ? throw new IOException("silinemedi") : null;
}
