using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.Modules.Crm.Quotes.Pdf;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Crm.Quotes;

/// <summary>
/// Sends, revises, closes and reopens a quote and ties a card to a line of it (ADR 0030). Each action locks the quote's row, does its work and writes the history in
/// one transaction, and moves the quote's version, so of two actions on one version only the first is done.
/// </summary>
internal sealed class QuoteActions(
    CrmDbContext db, ICompanyDirectory company, IProductCatalog catalog, QuoteSettingsStore settings, QuotePdfs pdfs, ICurrentUser user, TimeProvider clock)
{
    public const string SentAlreadyMessage = "Bu revizyon zaten gönderildi.";
    public const string DraftOpenMessage = "Teklifin gönderilmemiş bir taslağı var; önce gönderin ya da silin.";
    public const string NeverSentMessage = "Teklif henüz gönderilmedi; taslağı düzenleyin.";
    public const string NoDraftMessage = "Teklifin silinecek bir taslağı yok.";
    public const string FirstDraftMessage = "Teklifin ilk taslağı silinemez; teklifi kapatın.";
    public const string ClosedMessage = "Kapatılmış teklifte işlem yapılamaz; önce yeniden açın.";
    public const string OpenMessage = "Teklif zaten açık.";
    private const int NamedText = 100;
    public const string PendingMessage = "Yarım kalan bir sipariş var; önce tamamlayın.";
    public const string TieInDraftMessage = "Taslakta kart, teklif düzenlenirken bağlanır.";
    public const string VersionRequiredMessage = "Teklifin sürümü gerekli; teklifi yeniden açın.";

    /// <summary>What an action works on: the locked quote, its last revision, and the line of the history, which the action completes.</summary>
    private sealed record Step(Quote Quote, QuoteRevision Current, QuoteEvent Event)
    {
        public DateTimeOffset Now => Event.CreatedAt;

        public DateOnly Today => IstanbulTime.DayOf(Now);
    }

    /// <summary>Locks the draft for good and keeps its PDF as the customer gets it. What was open on the revision sent before it ends with this.</summary>
    public Task<QuoteOutcome> SendAsync(Guid id, QuoteActionRequest request, CancellationToken cancellationToken) =>
        ActAsync(id, QuoteEventKind.Sent, request.RowVersion, null, async step =>
        {
            var revision = step.Current;
            if (revision.SentAt is not null)
            {
                return QuoteOutcome.Conflict(SentAlreadyMessage);
            }

            if (RowVersions.IsStale(request.RowVersion, revision.RowVersion))
            {
                return QuoteOutcome.Conflict(QuoteTexts.ChangedMeanwhile);
            }

            var lines = await LinesAsync(revision.Id, cancellationToken);
            if (QuoteRules.CheckSend(revision.ValidUntil, lines, step.Today) is { } problem)
            {
                return QuoteOutcome.Invalid(problem);
            }

            // Made and kept before the commit: a quote without its file is not sent.
            if (await pdfs.TryRenderAsync(step.Quote, revision, lines, isDraft: false, cancellationToken) is not { } file)
            {
                return QuoteOutcome.Conflict(QuotePdfs.NotSentMessage);
            }

            db.QuoteFiles.Add(new QuoteFile { RevisionId = revision.Id, Content = file });
            (revision.SentAt, revision.SentBy) = (step.Now, user.UserId);
            return null;
        }, cancellationToken);

    /// <summary>The next revision as a draft: today's date, the default validity, and of the lines what is still open.</summary>
    public Task<QuoteOutcome> ReviseAsync(Guid id, QuoteActionRequest request, CancellationToken cancellationToken) =>
        ActAsync(id, QuoteEventKind.RevisionOpened, request.RowVersion, null, async step =>
        {
            var from = step.Current;
            if (from.SentAt is null)
            {
                return QuoteOutcome.Conflict(from.No == 1 ? NeverSentMessage : DraftOpenMessage);
            }

            if (RowVersions.IsStale(request.RowVersion, step.Quote.RowVersion))
            {
                return QuoteOutcome.Conflict(QuoteTexts.ChangedMeanwhile);
            }

            var revision = new QuoteRevision
            {
                Id = Guid.CreateVersion7(),
                QuoteId = id,
                No = from.No + 1,
                QuoteDate = step.Today,
                ValidUntil = step.Today.AddDays((await settings.DefaultsAsync(cancellationToken)).ValidityDays),
                ContactId = from.ContactId,
                ContactName = from.ContactName,
                Subject = from.Subject,
                PaymentTerms = from.PaymentTerms,
                DeliveryTerms = from.DeliveryTerms,
                Notes = from.Notes,
                InternalNote = from.InternalNote,
                ShowDiscount = from.ShowDiscount,
                InfoRateUsd = from.InfoRateUsd,
                InfoRateEur = from.InfoRateEur,
            };
            var lines = await LinesAsync(from.Id, cancellationToken);
            var open = await db.OpenQuantitiesAsync(lines, cancellationToken);
            db.QuoteRevisions.Add(revision);
            db.QuoteLines.AddRange(QuoteRules.OpenLines(lines, open, revision.Id));
            step.Event.RevisionNo = revision.No;
            return null;
        }, cancellationToken);

    /// <summary>Deletes the draft beside a sent revision; its number is given again.</summary>
    public Task<QuoteOutcome> DiscardDraftAsync(Guid id, QuoteActionRequest request, CancellationToken cancellationToken) =>
        ActAsync(id, QuoteEventKind.RevisionDiscarded, request.RowVersion, null, async step =>
        {
            var draft = step.Current;
            if (draft.SentAt is not null)
            {
                return QuoteOutcome.Conflict(NoDraftMessage);
            }

            if (draft.No == 1)
            {
                return QuoteOutcome.Conflict(FirstDraftMessage);
            }

            if (RowVersions.IsStale(request.RowVersion, draft.RowVersion))
            {
                return QuoteOutcome.Conflict(QuoteTexts.ChangedMeanwhile);
            }

            await db.QuoteLines.Where(l => l.RevisionId == draft.Id).ExecuteDeleteAsync(cancellationToken);
            db.QuoteRevisions.Remove(draft);
            return null;
        }, cancellationToken);

    /// <summary>Closes the quote as lost or simply as closed; a draft stays and is there again after a reopening.</summary>
    public Task<QuoteOutcome> CloseAsync(Guid id, CloseQuoteRequest request, CancellationToken cancellationToken)
    {
        var clean = request with { Note = CrmRules.Clean(request.Note) };
        if (QuoteRules.CheckClose(clean) is { } problem)
        {
            return Task.FromResult(QuoteOutcome.Invalid(problem));
        }

        return ActAsync(id, QuoteEventKind.Closed, request.RowVersion, clean, step =>
        {
            if (RowVersions.IsStale(request.RowVersion, step.Quote.RowVersion))
            {
                return Task.FromResult<QuoteOutcome?>(QuoteOutcome.Conflict(QuoteTexts.ChangedMeanwhile));
            }

            (step.Quote.CloseKind, step.Quote.LossReason, step.Quote.CloseNote) = (clean.Kind, clean.LossReason, clean.Note);
            (step.Quote.ClosedAt, step.Quote.ClosedBy) = (step.Now, user.UserId);
            (step.Event.CloseKind, step.Event.LossReason, step.Event.Note) = (clean.Kind, clean.LossReason, clean.Note);
            return Task.FromResult<QuoteOutcome?>(null);
        }, cancellationToken);
    }

    public Task<QuoteOutcome> ReopenAsync(Guid id, QuoteActionRequest request, CancellationToken cancellationToken) =>
        ActAsync(id, QuoteEventKind.Reopened, request.RowVersion, null, step =>
        {
            if (RowVersions.IsStale(request.RowVersion, step.Quote.RowVersion))
            {
                return Task.FromResult<QuoteOutcome?>(QuoteOutcome.Conflict(QuoteTexts.ChangedMeanwhile));
            }

            (step.Quote.CloseKind, step.Quote.LossReason, step.Quote.CloseNote, step.Quote.ClosedAt, step.Quote.ClosedBy) = (null, null, null, null, null);
            return Task.FromResult<QuoteOutcome?>(null);
        }, cancellationToken);

    /// <summary>Ties a free-text line of the sent revision to the card it is ordered as, or unties it: the one thing of it that may change.</summary>
    public Task<QuoteOutcome> TieCardAsync(Guid id, Guid lineId, TieQuoteLineRequest request, CancellationToken cancellationToken) =>
        ActAsync(id, QuoteEventKind.CardTied, request.RowVersion, null, async step =>
        {
            if (step.Current.SentAt is null)
            {
                return QuoteOutcome.Conflict(TieInDraftMessage);
            }

            if (RowVersions.IsStale(request.RowVersion, step.Quote.RowVersion))
            {
                return QuoteOutcome.Conflict(QuoteTexts.ChangedMeanwhile);
            }

            if (await db.QuoteLines.SingleOrDefaultAsync(l => l.Id == lineId && l.RevisionId == step.Current.Id, cancellationToken) is not { } line)
            {
                return new(404);
            }

            if (line.ProductId is not null)
            {
                return QuoteOutcome.Invalid(new("productId", "Bu satırın kartı belli; yalnız serbest satır karta bağlanır."));
            }

            // The history only names the line; its whole text stands on it.
            var name = line.Description.Length <= NamedText ? line.Description : line.Description[..NamedText] + "…";
            if (request.ProductId is { } productId)
            {
                var card = await catalog.FindAsync(productId, cancellationToken);
                if (QuoteRules.CheckOrderCard(card, line.UnitId, line.Quantity, await catalog.GetUnitFactorsAsync([productId], cancellationToken)) is { } wrong)
                {
                    return QuoteOutcome.Invalid(new("productId", wrong));
                }

                step.Event.Note = $"{name} → {card!.InternalCode}";
            }
            else
            {
                step.Event.Note = $"{name}: kart bağı kaldırıldı";
            }

            line.OrderProductId = request.ProductId;
            return null;
        }, cancellationToken, lineId, request.ProductId);

    /// <summary>
    /// What the actions share. A request that was done before (its answer was lost) answers the quote as it stands now;
    /// <paramref name="act"/> changes the rows or says why not, and then nothing is written.
    /// </summary>
    private async Task<QuoteOutcome> ActAsync(
        Guid id, QuoteEventKind kind, byte[]? version, CloseQuoteRequest? closing, Func<Step, Task<QuoteOutcome?>> act, CancellationToken cancellationToken,
        params object?[] more)
    {
        if (version is null)
        {
            return QuoteOutcome.Invalid(new("rowVersion", VersionRequiredMessage));
        }

        var hash = QuoteRules.HashOf(kind, user.UserId, version, closing, more);
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await db.LockQuoteAsync(id, companyId, cancellationToken) is not { } quote)
        {
            return new(404);
        }

        if (await db.QuoteEvents.AnyAsync(e => e.QuoteId == id && e.RequestHash == hash, cancellationToken))
        {
            return new(200, id);
        }

        if (quote.CloseKind is null == (kind == QuoteEventKind.Reopened))
        {
            return QuoteOutcome.Conflict(quote.CloseKind is null ? OpenMessage : ClosedMessage);
        }

        // Its order may exist already: nothing else happens to the quote before that is known.
        if (await db.QuoteOrders.AnyAsync(o => o.QuoteId == id && o.State == QuoteOrderProgress.Pending, cancellationToken))
        {
            return QuoteOutcome.Conflict(PendingMessage);
        }

        var current = await db.QuoteRevisions.Where(r => r.QuoteId == id).OrderByDescending(r => r.No).FirstAsync(cancellationToken);
        var step = new Step(quote, current, new QuoteEvent
        {
            QuoteId = id, Kind = kind, RevisionNo = current.No, RequestHash = hash, CreatedAt = clock.GetUtcNow(), CreatedBy = user.UserId,
        });
        if (await act(step) is { } refused)
        {
            return refused;
        }

        // The quote's version moves with every action, also when only its revisions changed.
        db.Entry(quote).State = EntityState.Modified;
        db.QuoteEvents.Add(step.Event);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(200, id);
    }

    private Task<List<QuoteLine>> LinesAsync(Guid revisionId, CancellationToken cancellationToken) =>
        db.QuoteLines.AsNoTracking().Where(l => l.RevisionId == revisionId).OrderBy(l => l.LineNo).ToListAsync(cancellationToken);
}
