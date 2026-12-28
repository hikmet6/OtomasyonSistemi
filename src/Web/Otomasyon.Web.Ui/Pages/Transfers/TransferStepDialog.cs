using Microsoft.AspNetCore.Components;
using MudBlazor;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.Web.Ui.Pages.Transfers;

/// <summary>What a step's window closes with: the transfer as it now stands, and whether the server had written it before.</summary>
public sealed record TransferStepDone(TransferDetail Transfer, bool AlreadyPosted = false);

/// <summary>
/// What the windows of a transfer's steps share (T2-06): Araç çıktı, Teslim al, Rafa geri al, İptal. A confirmed request whose
/// answer was lost is kept as the pick list page keeps a "Bulunamadı": the window cannot be closed by accident or changed, and
/// "Yeniden gönder" sends the very same request with its key, whatever the transfer shows by then. A live read that shows what
/// was asked for is its answer too, whether it comes before or after the loss. "Vazgeç" gives it up.
/// </summary>
/// <typeparam name="TRequest">The step's request, with its key when it has one.</typeparam>
public abstract class TransferStepDialog<TRequest> : ComponentBase, IDisposable
    where TRequest : class
{
    private TRequest? kept;
    private TransferDetail before = null!;
    private TransferDetail latest = null!;
    private DialogOptions opened = new();
    private LiveRefresher? live;
    private bool closed;

    [Inject]
    protected ITransfersClient Transfers { get; set; } = null!;

    [Inject]
    private LiveUpdates Live { get; set; } = null!;

    [CascadingParameter]
    protected IMudDialogInstance MudDialog { get; set; } = null!;

    [Parameter]
    public TransferDetail Transfer { get; set; } = null!;

    protected ApiResult? Failure { get; private set; }

    protected bool Busy { get; private set; }

    /// <summary>The answer of the last request was lost; it waits to be sent again.</summary>
    protected bool Lost => kept is not null && !Busy;

    /// <summary>Nothing in the window can be changed: it is sending, or what it sent may have been written.</summary>
    protected bool Held => Busy || kept is not null;

    /// <summary>The request the window stands for, with a new key; null while something is missing.</summary>
    protected abstract TRequest? Compose(string key);

    protected abstract Task<ApiResult<TransferStepDone>> SendAsync(TRequest request);

    /// <summary>Whether the transfer as it now stands shows that the request was written.</summary>
    protected abstract bool IsShown(TRequest sent, TransferDetail before, TransferDetail now);

    /// <summary>A refusal was answered and the transfer read again: the window shows it and keeps what was typed.</summary>
    protected virtual void Follow(TransferDetail now) => Transfer = now;

    protected override void OnInitialized()
    {
        (latest, opened) = (Transfer, MudDialog.Options);
        live = new LiveRefresher(Live, [LiveTopic.Transfers], s => TransferScreen.Concerns(s, Transfer.Header.Id, Transfer), () => InvokeAsync(ReadAsync));
    }

    public void Dispose()
    {
        closed = true;
        live?.Dispose();
        GC.SuppressFinalize(this);
    }

    protected async Task SubmitAsync()
    {
        if (Busy || closed)
        {
            return;
        }

        if (kept is null)
        {
            if (Compose(Guid.NewGuid().ToString("N")) is not { } composed)
            {
                return;
            }

            (kept, before) = (composed, latest);
        }

        var sent = kept;
        (Busy, Failure) = (true, null);
        await MudDialog.HoldAsync(held: true, opened);
        var result = await SendAsync(sent);
        Busy = false;
        if (closed)
        {
            return;
        }

        if (result.Succeeded)
        {
            Close(result.Value!);
        }
        else if (result.NoAnswer)
        {
            // The live read may have brought what was written before its own answer failed.
            Failure = result;
            Settle();
        }
        else
        {
            (Failure, kept) = (result, null);
            await MudDialog.HoldAsync(held: false, opened);
            await ReadAsync();
            Follow(latest);
        }
    }

    private async Task ReadAsync()
    {
        var read = await Transfers.GetAsync(Transfer.Header.Id);
        if (read.Succeeded && !closed)
        {
            latest = read.Value!;
            Settle();
        }
    }

    private void Settle()
    {
        if (Lost && IsShown(kept!, before, latest))
        {
            Close(new TransferStepDone(latest));
        }
    }

    private void Close(TransferStepDone done)
    {
        closed = true;
        MudDialog.Close(DialogResult.Ok(done));
    }

    /// <summary>A stock step's answer as the window closes with it.</summary>
    protected static ApiResult<TransferStepDone> Done(ApiResult<TransferOperationResult> result) => result.Succeeded
        ? ApiResult<TransferStepDone>.Success(new TransferStepDone(result.Value!.Transfer, result.Value.Operation.AlreadyPosted))
        : ApiResult<TransferStepDone>.Failed(result);
}

/// <summary>Opens the windows of a transfer's steps, from the transfer's own page and from Gidecekler.</summary>
public static class TransferSteps
{
    private static readonly DialogOptions options = new() { MaxWidth = MaxWidth.Small, FullWidth = true, CloseOnEscapeKey = true };

    /// <summary>What the step wrote; null when the window was closed without it.</summary>
    public static async Task<TransferStepDone?> ShowStepAsync<TDialog>(this IDialogService dialogs, string title, TransferDetail transfer)
        where TDialog : IComponent
    {
        var parameters = new DialogParameters { ["Transfer"] = transfer };
        var dialog = await dialogs.ShowAsync<TDialog>($"{title} · {transfer.Header.Code}", parameters, options);
        return await dialog.Result is { Canceled: false, Data: TransferStepDone done } ? done : null;
    }
}
