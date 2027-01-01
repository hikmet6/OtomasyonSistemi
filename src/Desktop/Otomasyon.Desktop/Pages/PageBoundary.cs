using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace Otomasyon.Desktop.Pages;

/// <summary>Catches what a page throws, and hands it to the tab instead of to Blazor's own log line, which would quote the exception's text.</summary>
public sealed class PageBoundary : ErrorBoundary
{
    /// <summary>A list with a fault in every row throws that often in one drawing. Past this number Blazor throws it on, and there is nobody above.</summary>
    public PageBoundary() => MaximumErrorCount = 10_000;

    [Parameter, EditorRequired]
    public Action<Exception> Failed { get; set; } = default!;

    protected override async Task OnErrorAsync(Exception exception)
    {
        Failed(exception);
        // For every further error of the same drawing Blazor empties the place once more, and that would be the last thing it does.
        await Task.Yield();
        StateHasChanged();
    }
}
