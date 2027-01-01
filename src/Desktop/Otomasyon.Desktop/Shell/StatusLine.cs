namespace Otomasyon.Desktop.Shell;

/// <summary>Stands in for the one half A of slice 05b writes, until both are joined.</summary>
public sealed class StatusLine
{
    internal event Action<string>? Said;

    public void Say(string text, bool warning = false) => Said?.Invoke(text);
}
