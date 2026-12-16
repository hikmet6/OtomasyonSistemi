using MudBlazor;

namespace Otomasyon.Web.Ui.Scanning;

/// <summary>Tara's two uses: the top and bottom bars' general scan, and a form box's camera button.</summary>
public enum ScanMode
{
    General,
    ReturnText,
}

/// <summary>Opens Tara.</summary>
public static class Scan
{
    private static readonly DialogOptions Options = new() { MaxWidth = MaxWidth.Small, FullWidth = true, CloseOnEscapeKey = true };

    /// <summary>The general scan: a reading opens Raf Sorgula or Ürün Ara.</summary>
    public static Task OpenAsync(IDialogService dialogs) =>
        dialogs.ShowAsync<ScanDialog>(ScanTexts.Title, new DialogParameters<ScanDialog> { { d => d.Mode, ScanMode.General } }, Options);

    /// <summary>A form box's camera: the text read, or null when the dialog was closed.</summary>
    public static async Task<string?> ReadTextAsync(IDialogService dialogs, string title)
    {
        var parameters = new DialogParameters<ScanDialog> { { d => d.Mode, ScanMode.ReturnText }, { d => d.Title, title } };
        var dialog = await dialogs.ShowAsync<ScanDialog>(title, parameters, Options);
        var result = await dialog.Result;
        return result is { Canceled: false, Data: string text } ? text : null;
    }
}
