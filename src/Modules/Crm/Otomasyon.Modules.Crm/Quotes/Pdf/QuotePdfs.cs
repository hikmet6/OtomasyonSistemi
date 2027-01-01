using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Crm.Quotes.Pdf;

/// <summary>A PDF to answer with, or why there is none; with neither the quote or the revision does not exist.</summary>
internal sealed record QuotePdfAnswer(string? FileName, byte[]? Content, string? Problem = null);

/// <summary>
/// The PDFs of the quotes (ADR 0031): made when a revision is sent and kept, made anew at each look at a draft. They carry the
/// customer's address, which is personal data: whoever hands one out asks for the right first.
/// </summary>
internal sealed partial class QuotePdfs(
    CrmDbContext db, SnapshotReads<CrmDbContext> snapshot, IQuotePdf pdf, ICompanyDirectory company, ICompanyProfile profile, IPartyDirectory parties,
    IUserDirectory users, TimeProvider clock, ILogger<QuotePdfs> logger)
{
    public const string NotMadeMessage = "Teklifin PDF'i hazırlanamadı. Tekrar deneyin; olmazsa satırlardaki ve notlardaki metinleri kontrol edin.";
    public const string NotSentMessage = "Teklifin PDF'i hazırlanamadığı için teklif gönderilmedi. Tekrar deneyin; olmazsa satırlardaki ve notlardaki metinleri kontrol edin.";
    public const string NotKeptMessage = "Bu revizyon gönderildiğinde PDF saklanmamış.";

    public async Task<QuotePdfAnswer> FindAsync(Guid id, int no, CancellationToken cancellationToken)
    {
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var (quote, revision, lines, kept) = await snapshot.ReadAsync(() => ReadAsync(id, no, companyId, cancellationToken), cancellationToken);
        if (quote is null || revision is null)
        {
            return new(null, null);
        }

        var isDraft = revision.SentAt is null;
        var content = isDraft ? await TryRenderAsync(quote, revision, lines, isDraft: true, cancellationToken) : kept;
        return content is null
            ? new(null, null, isDraft ? NotMadeMessage : NotKeptMessage)
            : new(QuotePdfModel.FileName(quote.Code, no, isDraft), content);
    }

    private async Task<(Quote? Quote, QuoteRevision? Revision, List<QuoteLine> Lines, byte[]? Kept)> ReadAsync(
        Guid id, int no, Guid companyId, CancellationToken cancellationToken)
    {
        var quote = await db.Quotes.AsNoTracking().SingleOrDefaultAsync(q => q.Id == id && q.CompanyId == companyId, cancellationToken);
        var revision = quote is null ? null : await db.QuoteRevisions.AsNoTracking().SingleOrDefaultAsync(r => r.QuoteId == id && r.No == no, cancellationToken);
        if (revision is null)
        {
            return (quote, null, [], null);
        }

        return revision.SentAt is null
            ? (quote, revision, await db.QuoteLines.AsNoTracking().Where(l => l.RevisionId == revision.Id).OrderBy(l => l.LineNo).ToListAsync(cancellationToken), null)
            : (quote, revision, [], await db.QuoteFiles.Where(f => f.RevisionId == revision.Id).Select(f => f.Content).SingleOrDefaultAsync(cancellationToken));
    }

    /// <summary>The file, or null when it could not be made, which is written to the log; a failed reading throws as everywhere.</summary>
    public async Task<byte[]?> TryRenderAsync(Quote quote, QuoteRevision revision, IReadOnlyList<QuoteLine> lines, bool isDraft, CancellationToken cancellationToken)
    {
        var settings = await db.QuoteSettings.AsNoTracking().SingleAsync(s => s.CompanyId == quote.CompanyId, cancellationToken);
        var preparedBy = revision.CreatedBy is { } writer ? (await users.FindManyAsync([writer], cancellationToken)).GetValueOrDefault(writer)?.FullName : null;
        var model = QuotePdfModel.Of(
            quote, revision, lines, settings, await profile.GetAsync(cancellationToken), await parties.FindAddressAsync(quote.PartyId, cancellationToken), preparedBy, isDraft);
        return await TryRenderAsync(model, cancellationToken);
    }

    /// <summary>An invented quote with the settings as they are typed, saved or not.</summary>
    public async Task<byte[]?> TrySampleAsync(SaveQuoteSettingsRequest settings, string? preparedBy, CancellationToken cancellationToken)
    {
        var today = IstanbulTime.DayOf(clock.GetUtcNow());
        QuotePdfLine Line(string code, string text, decimal quantity, decimal list, decimal percent, string currency, string delivery, bool alternative = false) => new(
            alternative, code, text, "Örnek", quantity, "Adet", list, percent, QuoteMath.Net(list, percent), currency, settings.VatRate, delivery);
        var model = new QuotePdfModel(
            await profile.GetAsync(cancellationToken), "ÖRNEK", 1, IsDraft: true, today, today.AddDays(settings.ValidityDays), "Örnek Müşteri A.Ş.",
            "Örnek Mah. Deneme Cad. No: 1", "Örnek Kişi", "Örnek teklif", settings.PaymentTerms, settings.DeliveryTerms, null, settings.GeneralTerms, settings.BankDetails,
            preparedBy, ShowDiscount: true,
            [
                Line("ÖRN-1", "Sabit bilyalı rulman", 10, 100, 10, "TRY", "Stoktan"),
                Line("ÖRN-2", "Aynı ölçüde başka marka", 10, 90, 0, "TRY", "1 hafta", alternative: true),
                Line("ÖRN-3", "V kayışı", 4, 12.5m, 0, "EUR", "2 hafta"),
            ]);
        return await TryRenderAsync(model, cancellationToken);
    }

    private async Task<byte[]?> TryRenderAsync(QuotePdfModel model, CancellationToken cancellationToken)
    {
        try
        {
            return await pdf.RenderAsync(model, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested) // Whatever the library says: the user gets a sentence, the log the reason.
        {
            NotMade(logger, exception, model.Code, model.RevisionNo);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The PDF of {Code} R{Revision} could not be made.")]
    private static partial void NotMade(ILogger logger, Exception exception, string code, int revision);
}
