using MudBlazor;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>
/// A window that is sending cannot be closed: Esc and a click beside it would hide what the server answers, and the user
/// would not know whether the goods went out (T2-04, P-15). The window disables its own "Vazgeç" as well.
/// </summary>
public static class DialogHold
{
    /// <summary>Holds the window, or gives it back <paramref name="opened"/>, the options it opened with.</summary>
    public static Task HoldAsync(this IMudDialogInstance dialog, bool held, DialogOptions opened) =>
        dialog.SetOptionsAsync(held ? opened with { CloseOnEscapeKey = false, BackdropClick = false, CloseButton = false } : opened);
}
