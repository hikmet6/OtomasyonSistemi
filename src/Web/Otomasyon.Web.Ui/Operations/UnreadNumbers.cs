using MudBlazor;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>
/// The number boxes on screen whose text is no number (T2-06, A-1). Such a box has no value to give, and its page cannot
/// tell that from an empty one: a price would be saved as "none". So whatever saves, sends or confirms asks here first.
/// </summary>
public sealed class UnreadNumbers
{
    // The boxes somebody has typed in, in that order; whether one is unread is asked when it matters.
    private readonly List<NumberBox> boxes = [];

    /// <summary>Whether a box of this window (null: of the page itself) shows a text that is no number.</summary>
    public bool Any(IMudDialogInstance? window) => First(window) is not null;

    /// <summary>
    /// The first thing a save does: true when it may not go on. The box says why, and the user is taken to it. While every box
    /// is readable the answer is there at once, so a second press of the button finds the page busy as before.
    /// </summary>
    public async Task<bool> StopAsync(IMudDialogInstance? window)
    {
        if (First(window) is not { } box)
        {
            return false;
        }

        await box.FocusAsync();
        return true;
    }


    /// <summary>The page puts new boxes in the place of these (another filter): what stood in them no longer counts, though they are still drawn.</summary>
    public void Forget(IMudDialogInstance? window) => boxes.RemoveAll(b => ReferenceEquals(b.Window, window));

    internal void Note(NumberBox box)
    {
        if (!boxes.Contains(box))
        {
            boxes.Add(box);
        }
    }

    internal void Leave(NumberBox box) => boxes.Remove(box);

    private NumberBox? First(IMudDialogInstance? window) => boxes.FirstOrDefault(b => b.IsUnread && ReferenceEquals(b.Window, window));
}
