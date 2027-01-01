using Microsoft.AspNetCore.Components;

namespace Otomasyon.Desktop.Tabs;

/// <summary>Lets Blazor run a page on the thread of the window.</summary>
internal sealed class UiDispatcher(System.Windows.Threading.Dispatcher window) : Dispatcher
{
    public override bool CheckAccess() => window.CheckAccess();

    // Async throughout: what the work throws belongs into the task, as with Blazor's own dispatcher, not into the caller's face.
    public override async Task InvokeAsync(Action workItem)
    {
        if (CheckAccess())
        {
            workItem();
        }
        else
        {
            await window.InvokeAsync(workItem).Task.ConfigureAwait(false);
        }
    }

    public override async Task InvokeAsync(Func<Task> workItem) =>
        await (CheckAccess() ? workItem() : window.InvokeAsync(workItem).Task.Unwrap()).ConfigureAwait(false);

    public override async Task<TResult> InvokeAsync<TResult>(Func<TResult> workItem) =>
        CheckAccess() ? workItem() : await window.InvokeAsync(workItem).Task.ConfigureAwait(false);

    public override async Task<TResult> InvokeAsync<TResult>(Func<Task<TResult>> workItem) =>
        await (CheckAccess() ? workItem() : window.InvokeAsync(workItem).Task.Unwrap()).ConfigureAwait(false);
}
