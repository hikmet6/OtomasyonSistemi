namespace Otomasyon.Infrastructure.Persistence;

/// <summary>
/// The version an edit window opened against the one the row has now. It is asked before the request is checked: a window
/// opened before a colleague's change is told about the change, not about a rule the change made it break. The save checks the
/// version once more, for a change that comes in between.
/// </summary>
public static class RowVersions
{
    /// <summary>Whether the record changed after it was opened; a request without a version (an old tab, an import) never is.</summary>
    public static bool IsStale(byte[]? opened, byte[] current) => opened is not null && !opened.AsSpan().SequenceEqual(current);
}
