using MudBlazor;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>A box whose text may give no value: a number, a day, or a shelf (T2-09).</summary>
internal interface IUnreadBox
{
    IMudDialogInstance? Window { get; }

    /// <summary>The part of the page that is saved by itself, a card of a list; null for a box of the whole page.</summary>
    object? Part { get; }

    bool IsUnread { get; }

    /// <summary>Done once the text was read: at once for a number, with the answer for a shelf that is still looked up.</summary>
    Task Reading => Task.CompletedTask;

    ValueTask FocusAsync();
}

/// <summary>
/// The boxes on screen whose text is no number (T2-06, A-1) or no shelf (T2-09). Such a box has no value to give, and its page cannot
/// tell that from an empty one: a price would be saved as "none", goods taken from the suggested shelf. So whatever saves, sends or
/// confirms asks here first.
/// </summary>
public sealed class UnreadNumbers
{
    /// <summary>The name of the cascading value that tells a box which part of its page it belongs to.</summary>
    public const string Part = "UnreadPart";

    // The boxes somebody has typed in, in that order; whether one is unread is asked when it matters.
    private readonly List<IUnreadBox> boxes = [];

    // The windows, pages and cards with a press that waits for a shelf.
    private readonly HashSet<(IMudDialogInstance? Window, object? Part)> waiting = [];

    /// <summary>Whether a box of this window (null: of the page itself) shows a text that gives no value.</summary>
    public bool Any(IMudDialogInstance? window) => First(window) is not null;

    /// <summary>
    /// The first thing a save does: true when it may not go on. The box says why, and the user is taken to it. While every box
    /// is readable the answer is there at once, so a second press of the button finds the page busy as before. While a shelf is still
    /// looked up the press waits: found, it goes on with that shelf; not found, it stops at the box. A second press meanwhile stops,
    /// for the first one goes on, and so does a press whose box is gone by then (the page was left, the window closed).
    /// </summary>
    /// <param name="window">The window that saves; null for the page itself.</param>
    /// <param name="part">Of a page that saves one card at a time, the card: the boxes of the others are not asked. Null asks them all.</param>
    public async Task<bool> StopAsync(IMudDialogInstance? window, object? part = null)
    {
        if (!waiting.Add((window, part)))
        {
            return true;
        }

        try
        {
            while (First(window, part) is { } box)
            {
                if (box.Reading.IsCompleted)
                {
                    await box.FocusAsync();
                    return true;
                }

                await box.Reading;
                if (!boxes.Contains(box))
                {
                    return true;
                }
            }

            return false;
        }
        finally
        {
            waiting.Remove((window, part));
        }
    }

    /// <summary>The page puts new boxes in the place of these (another filter): what stood in them no longer counts, though they are still drawn.</summary>
    public void Forget(IMudDialogInstance? window) => boxes.RemoveAll(b => ReferenceEquals(b.Window, window));

    internal void Note(IUnreadBox box)
    {
        if (!boxes.Contains(box))
        {
            boxes.Add(box);
        }
    }

    internal void Leave(IUnreadBox box) => boxes.Remove(box);

    /// <summary>A box already read comes before one still looked up: it stops the save whatever the other one gives.</summary>
    private IUnreadBox? First(IMudDialogInstance? window, object? part = null) =>
        boxes.Where(b => b.IsUnread && ReferenceEquals(b.Window, window) && (part is null || ReferenceEquals(b.Part, part)))
            .OrderByDescending(b => b.Reading.IsCompleted).FirstOrDefault();
}
