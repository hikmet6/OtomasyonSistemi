namespace Otomasyon.Web.Ui.Search;

/// <summary>
/// The search box over a list that searches while the user types (T2-07, P-9). The server refuses one character, so one in the box
/// leaves the list as it is: whatever reads the list, exports it or writes its address goes by <see cref="Shown"/>, not by the box.
/// </summary>
public sealed class ListSearch
{
    public const int MinLength = 2;

    /// <summary>What stands in the box.</summary>
    public string? Typed { get; set; }

    /// <summary>The search of the list on the screen; null is the whole list.</summary>
    public string? Shown { get; private set; }

    /// <summary>
    /// Takes what was typed as the list's search. False when there is nothing to read: one character, or the search the list has
    /// already; <paramref name="again"/> asks for that one too, because its last reading failed.
    /// </summary>
    public bool Take(bool again = false)
    {
        var trimmed = Typed?.Trim() ?? string.Empty;
        if (trimmed.Length is > 0 and < MinLength)
        {
            return false;
        }

        var wanted = trimmed.Length == 0 ? null : trimmed;
        var changed = wanted != Shown;
        Shown = wanted;
        return changed || again;
    }

    /// <summary>The box and the list as an address asks for them; an address with one character shows the whole list.</summary>
    public void Open(string? text)
    {
        (Typed, Shown) = (text, null);
        Take();
    }
}
