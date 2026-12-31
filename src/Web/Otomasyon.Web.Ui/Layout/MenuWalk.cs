using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Extensions;

namespace Otomasyon.Web.Ui.Layout;

/// <summary>
/// Keeps the arrow keys of the open menu around it on what the menu shows (T2-13): placed last in the menu's content, it draws nothing.
/// The library walks the items in the order they were created and keeps those that are gone until the menu closes, which is wrong for
/// content that changes while the menu is open. It has no way to say otherwise, so the two fields it walks by are set here; the tests
/// of the bell's keys fail should a newer version of it no longer have them.
/// </summary>
public sealed class MenuWalk : ComponentBase
{
    [CascadingParameter]
    public MudMenu? Menu { get; set; }

    /// <summary>The items drawn now, from top to bottom.</summary>
    [Parameter, EditorRequired]
    public Func<IReadOnlyList<MudMenuItem>> Shown { get; set; } = default!;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (Menu is not { } menu || !menu.GetState(x => x.Open))
        {
            return;
        }

        var shown = Shown();
        var items = Items(menu);
        if (items.SequenceEqual(shown))
        {
            return;
        }

        var at = FocusedIndex(menu);
        var focused = at >= 0 && at < items.Count ? items[at] : null;
        items.Clear();
        items.AddRange(shown);
        if (at < 0)
        {
            return;
        }

        var place = items.FindIndex(i => ReferenceEquals(i, focused));
        FocusedIndex(menu) = place >= 0 ? place : Math.Min(at, items.Count - 1);
        if (place < 0 && items.Count > 0)
        {
            // The row with the focus is gone and took it along; without it the menu hears no key.
            try
            {
                await shown[FocusedIndex(menu)].ElementReference.FocusAsync();
            }
            catch (JSException)
            {
                // The panel was closed meanwhile.
            }
        }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_menuItems")]
    private static extern ref List<object> Items(MudMenu menu);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_focusedIndex")]
    private static extern ref int FocusedIndex(MudMenu menu);
}
