using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace Otomasyon.Desktop.Pages;

/// <summary>Catches what a page throws, and hands it to the tab instead of to Blazor's own log line, which would quote the exception's text.</summary>
public sealed class PageBoundary : ErrorBoundary
{
    [Parameter, EditorRequired]
    public Action<Exception> Failed { get; set; } = default!;

    protected override Task OnErrorAsync(Exception exception)
    {
        Failed(exception);
        return Task.CompletedTask;
    }
}
