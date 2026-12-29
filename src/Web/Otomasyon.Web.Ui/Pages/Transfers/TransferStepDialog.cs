using Microsoft.AspNetCore.Components;
using MudBlazor;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.Web.Ui.Pages.Transfers;

/// <summary>
/// What a step's window closes with: the transfer as it now stands, whether the server had written it before, and the dispatch
/// slip of "Araç çıktı" or "Sevke ekle".
/// </summary>
public sealed record TransferStepDone(TransferDetail Transfer, bool AlreadyPosted = false, DispatchSlipItem? Slip = null)
{
    /// <summary>Goods taken over went straight to the order the transfer fetches them for (T2-08, K5).</summary>
    public bool ForOrder { get; init; }

    /// <summary>The delivery that followed the receipt in one press (T2-08, K12).</summary>
    public OrderOperationResult? Delivered { get; init; }
}

/// <summary>
/// What the windows of a transfer's steps share (T2-06): Araç çıktı, Teslim al, Rafa geri al, İptal. A confirmed request whose
/// answer was lost is kept as the pick list page keeps a "Bulunamadı": the window cannot be closed by accident or changed, and
/// "Yeniden gönder" sends the very same request with its key, whatever the transfer shows by then. For a step that happens
/// once, a live read that shows it done is its answer too, before or after the loss; goods that come or go back in parts have
/// no such state, so only the server's answer ends their window. "Vazgeç" gives the request up.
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

    [Inject]
    private UnreadNumbers Unread { get; set; } = null!;

    [Inject]
    private ISnackbar Snackbar { get; set; } = null!;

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

    /// <summary>The window is gone, with the page or by its own answer: nothing it still does is seen by anybody.</summary>
    protected bool Left => closed;

    /// <summary>The transfer as it was read last, live reads included; what the window sends is composed from <see cref="Transfer"/>.</summary>
    protected TransferDetail Latest => latest;

    /// <summary>The step as its button says it.</summary>
    protected abstract string Step { get; }

    /// <summary>What is said of a request whose answer was lost, once the window is gone; null when the page that opened it says it.</summary>
    protected virtual string? LostText => TransferTexts.LostElsewhere(Transfer.Header.Code, Step);

    /// <summary>What is said of a refusal that comes when the window is gone.</summary>
    protected virtual string RefusedText(ApiResult refusal) => TransferTexts.RefusedElsewhere(Transfer.Header.Code, Step, refusal.ErrorText);

    /// <summary>The request the window stands for, with a new key; null while something is missing.</summary>
    protected abstract TRequest? Compose(string key);

    protected abstract Task<ApiResult<TransferStepDone>> SendAsync(TRequest request);

    /// <summary>Goods of the transfer moved since the lost request was sent: by it, or by a colleague's step.</summary>
    protected bool Moved => Lost && TransferScreen.Moved(before, latest);

    /// <summary>Whether the transfer's state says that what the request asked for is done, whoever's request it was; figures never do.</summary>
    protected virtual bool IsDone(TRequest sent, TransferDetail now) => false;

    /// <summary>A refusal was answered and the transfer read again: the window shows it and keeps what was typed.</summary>
    protected virtual void Follow(TransferDetail now) => Transfer = now;

    protected override void OnInitialized()
    {
        (latest, opened) = (Transfer, MudDialog.Options);
        live = new LiveRefresher(Live, [LiveTopic.Transfers, LiveTopic.Reservations], s => TransferScreen.Concerns(s, Transfer.Header.Id, Transfer), () => InvokeAsync(ReadAsync));
    }

    public void Dispose()
    {
        if (Lost && !closed && LostText is { } said)
        {
            // Given up, or left with its page: what it sent may have been written.
            Snackbar.Add(said, Severity.Warning);
        }

        closed = true;
        live?.Dispose();
        GC.SuppressFinalize(this);
    }

    protected async Task SubmitAsync()
    {
        if (await Unread.StopAsync(MudDialog))
        {
            return;
        }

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
            SayWithoutWindow(result);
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

    /// <summary>The user went to another page meanwhile and the window went with it: what was not written, or may not have been, is said anyway.</summary>
    private void SayWithoutWindow(ApiResult result)
    {
        if (!result.Succeeded && (result.NoAnswer ? LostText : RefusedText(result)) is { } said)
        {
            Snackbar.Add(said, Severity.Warning);
        }
    }

    private async Task ReadAsync()
    {
        var read = await Transfers.GetAsync(Transfer.Header.Id);
        if (read.Succeeded && !closed)
        {
            latest = read.Value!;
            Settle();
            StateHasChanged();
        }
    }

    private void Settle()
    {
        if (Lost && IsDone(kept!, latest))
        {
            // Only "Araç çıktı" and a cancellation end by what the transfer shows; the vehicle leaves once, so its slip is the only one.
            Close(new TransferStepDone(latest, Slip: latest.Slips is [var only] ? only : null));
        }
    }

    private void Close(TransferStepDone done)
    {
        closed = true;
        MudDialog.Close(DialogResult.Ok(done));
    }

    /// <summary>The answer of a step that moves nothing, as the window closes with it.</summary>
    protected static ApiResult<TransferStepDone> Done(ApiResult<TransferDetail> result) => result.Succeeded
        ? ApiResult<TransferStepDone>.Success(new TransferStepDone(result.Value!))
        : ApiResult<TransferStepDone>.Failed(result);

    /// <summary>A stock step's answer as the window closes with it.</summary>
    protected static ApiResult<TransferStepDone> Done(ApiResult<TransferOperationResult> result) => result.Succeeded
        ? ApiResult<TransferStepDone>.Success(new TransferStepDone(result.Value!.Transfer, result.Value.Operation.AlreadyPosted, result.Value.Slip) { ForOrder = result.Value.ForOrder.Count > 0 })
        : ApiResult<TransferStepDone>.Failed(result);
}

/// <summary>What became of "Depoya gönder" when its window closed: a page may offer the same goods again only over fresh figures.</summary>
public sealed class SendingOutcome
{
    /// <summary>The transfer it opened; null when the window was closed without the server's word of one.</summary>
    public TransferDetail? Sent { get; private set; }

    /// <summary>A request went and its answer never came: the goods may be gone.</summary>
    public bool Unanswered { get; private set; }

    /// <summary>The last request was refused: what the page shows is older than the refusal.</summary>
    public bool Refused { get; private set; }

    internal void Sending() => (Unanswered, Refused) = (true, false);

    internal void Answered(ApiResult<TransferOperationResult> result) =>
        (Sent, Unanswered, Refused) = (result.Value?.Transfer, result.NoAnswer, !result.Succeeded && !result.NoAnswer);
}

/// <summary>Opens the windows of a transfer's steps, from the transfer's own page and from Gidecekler.</summary>
public static class TransferSteps
{
    private static readonly DialogOptions options = new() { MaxWidth = MaxWidth.Small, FullWidth = true, CloseOnEscapeKey = true };

    /// <summary>What the step wrote; null when the window was closed without it.</summary>
    public static async Task<TransferStepDone?> ShowStepAsync<TDialog>(
        this IDialogService dialogs, string title, TransferDetail transfer, TransferSurplusInfo? surplus = null)
        where TDialog : IComponent
    {
        var parameters = new DialogParameters { ["Transfer"] = transfer };
        if (surplus is not null)
        {
            parameters.Add("Surplus", surplus);
        }

        var dialog = await dialogs.ShowAsync<TDialog>($"{title} · {transfer.Header.Code}", parameters, options);
        return await dialog.Result is { Canceled: false, Data: TransferStepDone done } ? done : null;
    }

    /// <summary>"Depoya gönder" (K19): the transfer it opened, or why there is none.</summary>
    public static async Task<SendingOutcome> SendIncomingAsync(
        this IDialogService dialogs, string step, Guid sourceBranchId, IReadOnlyList<GoodsToSend> lines, Guid? targetBranchId = null, string? note = null,
        DocumentRef? source = null)
    {
        var outcome = new SendingOutcome();
        var parameters = new DialogParameters<SendIncomingDialog>
        {
            { d => d.Outcome, outcome }, { d => d.SourceDocument, source },
            { d => d.Step, step }, { d => d.SourceBranchId, sourceBranchId }, { d => d.Lines, lines }, { d => d.TargetBranchId, targetBranchId }, { d => d.Note, note },
        };
        var dialog = await dialogs.ShowAsync<SendIncomingDialog>(step, parameters, options);
        await dialog.Result;
        return outcome;
    }
}
