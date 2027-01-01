using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Crm.Quotes;

/// <summary>What a save of a quote came to: the quote, or why nothing was written. <see cref="Status"/> 404 says neither.</summary>
internal sealed record QuoteOutcome(int Status, Guid Id = default, CrmProblem? Problem = null)
{
    public static QuoteOutcome Invalid(CrmProblem problem) => new(400, Problem: problem);

    /// <summary>A conflict of the whole quote; with a field, of that field.</summary>
    public static QuoteOutcome Conflict(string message, string field = "") => new(409, Problem: new(field, message));
}

/// <summary>Writes the draft of a quote as a whole (ADR 0030).</summary>
internal sealed class QuoteWriter(
    CrmDbContext db, ICompanyDirectory company, IPartyDirectory parties, IProductCatalog catalog, CrmAccess access, ICurrentUser user, TimeProvider clock)
{
    /// <summary>A save of an older version: the editor offers "Son halini oku".</summary>
    public const string DraftStaleMessage = "Teklif siz düzenlerken başka biri tarafından değiştirildi; son halini okuyun.";
    public const string KeyReusedMessage = "Bu işlem anahtarı başka bir işlem için kullanıldı.";
    public const string SentMessage = "Gönderilen teklif değiştirilemez; revize edin.";

    /// <summary>Closing and reopening leave the version of the draft as it is, so the refused form can still be saved.</summary>
    public const string ClosedMessage = "Teklif kapatıldı. Başka bir sekmede yeniden açıp burada Kaydet'e basabilirsiniz; yazdıklarınız duruyor.";

    /// <summary>A new quote with its first revision (201); the same form with the same key answers the one it made (200).</summary>
    public async Task<QuoteOutcome> CreateAsync(SaveQuoteRequest request, CancellationToken cancellationToken)
    {
        if ((CrmRules.CheckKey(request.IdempotencyKey) ?? QuoteRules.CheckShape(request)) is { } unreadable)
        {
            return QuoteOutcome.Invalid(unreadable);
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var id = CrmRules.IdOf("quote", companyId, request.IdempotencyKey!);
        var hash = QuoteRules.HashOf(request);
        if (await MadeBeforeAsync(id, hash, cancellationToken) is { } before)
        {
            return before;
        }

        var (clean, problem) = QuoteRules.Check(request);
        if (problem is not null)
        {
            return QuoteOutcome.Invalid(problem);
        }

        var party = await parties.FindAsync(clean!.PartyId, cancellationToken);
        if (CheckParty(party) is { } wrongParty)
        {
            return QuoteOutcome.Invalid(wrongParty);
        }

        var quote = new Quote { Id = id, CompanyId = companyId, PartyId = party!.Id, PartyTitle = party.Name, RequestHash = hash };
        var revision = new QuoteRevision { Id = Guid.CreateVersion7(), QuoteId = id, No = 1 };
        if (await FillAsync(revision, clean, party.Id, partyChanged: true, cancellationToken) is { } wrongPerson)
        {
            return QuoteOutcome.Invalid(wrongPerson);
        }

        var (lines, wrongLine) = await ResolveLinesAsync(revision.Id, clean.Lines!, cancellationToken);
        if (wrongLine is not null)
        {
            return QuoteOutcome.Invalid(wrongLine);
        }

        quote.Code = QuoteRules.CodeFor(await db.NextQuoteNumberAsync(cancellationToken));
        db.Quotes.Add(quote);
        db.QuoteRevisions.Add(revision);
        db.QuoteLines.AddRange(lines!);
        db.QuoteEvents.Add(new QuoteEvent { QuoteId = id, Kind = QuoteEventKind.Created, RevisionNo = 1, CreatedAt = clock.GetUtcNow(), CreatedBy = user.UserId });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            // The same key was sent twice at once and the other one won.
            db.ChangeTracker.Clear();
            if (await MadeBeforeAsync(id, hash, cancellationToken) is { } winner)
            {
                return winner;
            }

            throw;
        }

        return new(201, id);
    }

    /// <summary>Replaces what the open draft says. The quote's row is locked first, so two saves come one after the other.</summary>
    public async Task<QuoteOutcome> SaveDraftAsync(Guid id, SaveQuoteRequest request, CancellationToken cancellationToken)
    {
        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await db.LockQuoteAsync(id, companyId, cancellationToken) is not { } quote)
        {
            return new(404);
        }

        var revision = await db.QuoteRevisions.Where(r => r.QuoteId == id).OrderByDescending(r => r.No).FirstAsync(cancellationToken);
        if (quote.CloseKind is not null)
        {
            return QuoteOutcome.Conflict(ClosedMessage);
        }

        if (revision.SentAt is not null)
        {
            return QuoteOutcome.Conflict(SentMessage);
        }

        if (RowVersions.IsStale(request.RowVersion, revision.RowVersion))
        {
            return QuoteOutcome.Conflict(DraftStaleMessage);
        }

        if (QuoteRules.CheckShape(request) is { } unreadable)
        {
            return QuoteOutcome.Invalid(unreadable);
        }

        var (clean, problem) = QuoteRules.Check(request);
        if (problem is not null)
        {
            return QuoteOutcome.Invalid(problem);
        }

        var partyChanged = clean!.PartyId != quote.PartyId;
        if (await MovePartyAsync(quote, clean.PartyId, cancellationToken) is { } wrongParty)
        {
            return QuoteOutcome.Invalid(wrongParty);
        }

        if (await FillAsync(revision, clean, quote.PartyId, partyChanged, cancellationToken) is { } wrongPerson)
        {
            return QuoteOutcome.Invalid(wrongPerson);
        }

        var (lines, wrongLine) = await ResolveLinesAsync(revision.Id, clean.Lines!, cancellationToken);
        if (wrongLine is not null)
        {
            return QuoteOutcome.Invalid(wrongLine);
        }

        // The version guards the lines too, so it moves even when only they changed.
        db.Entry(revision).State = EntityState.Modified;
        await db.QuoteLines.Where(l => l.RevisionId == revision.Id).ExecuteDeleteAsync(cancellationToken);
        db.QuoteLines.AddRange(lines!);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(200, id);
    }

    /// <summary>Who may be given a quote: an active customer or candidate (Aday). Only this method decides it.</summary>
    private static CrmProblem? CheckParty(PartyReference? party) =>
        party is null ? new("partyId", "Cari bulunamadı.")
        : !party.IsCustomer && !party.IsCandidate ? new("partyId", "Teklif yalnız müşteriye ya da aday müşteriye verilir; başka bir cari seçin.")
        : !party.IsActive ? new("partyId", "Pasif bir cari seçilemez.")
        : null;

    private async Task<QuoteOutcome?> MadeBeforeAsync(Guid id, byte[] hash, CancellationToken cancellationToken)
    {
        var made = await db.Quotes.AsNoTracking().Where(q => q.Id == id).Select(q => q.RequestHash).SingleOrDefaultAsync(cancellationToken);
        return made is null ? null
            : made.AsSpan().SequenceEqual(hash) ? new(200, id)
            : QuoteOutcome.Conflict(KeyReusedMessage, "idempotencyKey");
    }

    /// <summary>
    /// The customer and the title written then. Both stand once a revision was sent; until then the title follows the card. A
    /// customer who stays is not checked again: one made passive since does not lock the draft.
    /// </summary>
    private async Task<CrmProblem?> MovePartyAsync(Quote quote, Guid partyId, CancellationToken cancellationToken)
    {
        var changed = partyId != quote.PartyId;
        if (await db.QuoteRevisions.AnyAsync(r => r.QuoteId == quote.Id && r.SentAt != null, cancellationToken))
        {
            return changed ? new("partyId", "Gönderilmiş bir teklifin müşterisi değiştirilemez.") : null;
        }

        var party = await parties.FindAsync(partyId, cancellationToken);
        if (changed && CheckParty(party) is { } wrong)
        {
            return wrong;
        }

        (quote.PartyId, quote.PartyTitle) = (partyId, party?.Name ?? quote.PartyTitle);
        return null;
    }

    /// <summary>
    /// The head of the revision. The person is looked up only when another one is chosen, so the name written then stays; who may
    /// not see the persons cannot choose one, and an empty choice of theirs leaves the person of the same customer.
    /// </summary>
    private async Task<CrmProblem?> FillAsync(
        QuoteRevision revision, SaveQuoteRequest clean, Guid partyId, bool partyChanged, CancellationToken cancellationToken)
    {
        if (clean.ContactId is not { } chosen)
        {
            if (partyChanged || await access.SeesContactsAsync())
            {
                (revision.ContactId, revision.ContactName) = (null, null);
            }
        }
        else if (chosen != revision.ContactId || partyChanged)
        {
            if (!await access.SeesContactsAsync())
            {
                return new("contactId", "İlgili kişileri görme yetkiniz yok; kişi seçmeden kaydedin.");
            }

            var name = await db.Contacts.Where(c => c.Id == chosen && c.PartyId == partyId).Select(c => c.FullName).SingleOrDefaultAsync(cancellationToken);
            if (name is null)
            {
                return new("contactId", "Bu carinin ilgili kişilerinden birini seçin.");
            }

            (revision.ContactId, revision.ContactName) = (chosen, name);
        }

        revision.QuoteDate = clean.QuoteDate;
        revision.ValidUntil = clean.ValidUntil;
        revision.Subject = clean.Subject;
        revision.PaymentTerms = clean.PaymentTerms;
        revision.DeliveryTerms = clean.DeliveryTerms;
        revision.Notes = clean.Notes;
        revision.InternalNote = clean.InternalNote;
        revision.ShowDiscount = clean.ShowDiscount;
        revision.InfoRateUsd = clean.InfoRateUsd;
        revision.InfoRateEur = clean.InfoRateEur;
        return null;
    }

    /// <summary>The rows of the lines, with what their cards and units say today, or the first card or unit that will not do.</summary>
    private async Task<(List<QuoteLine>? Lines, CrmProblem? Problem)> ResolveLinesAsync(
        Guid revisionId, IReadOnlyList<SaveQuoteLine> lines, CancellationToken cancellationToken)
    {
        List<Guid> productIds =
        [
            .. lines.SelectMany(l => l.Alternatives!.SelectMany(a => new[] { a.ProductId, a.OrderProductId }).Prepend(l.OrderProductId).Prepend(l.ProductId))
                .OfType<Guid>().Distinct(),
        ];
        var products = await catalog.FindManyAsync(productIds, cancellationToken);
        var factors = await catalog.GetUnitFactorsAsync(productIds, cancellationToken);
        var brands = await catalog.GetBrandNamesAsync([.. products.Values.Select(p => p.BrandId).Distinct()], cancellationToken);
        var units = await catalog.GetUnitNamesAsync([.. lines.Select(l => l.UnitId).Distinct()], cancellationToken);
        var rows = new List<QuoteLine>();

        // Only a free-text line has one: on a card's line it is ignored.
        string? WrongOrderCard(Guid? product, Guid? orderProduct, SaveQuoteLine line) =>
            product is null && orderProduct is { } tied ? QuoteRules.CheckOrderCard(products.GetValueOrDefault(tied), line.UnitId, line.Quantity, factors) : null;

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var card = line.ProductId is { } productId ? products.GetValueOrDefault(productId) : null;
            if (line.ProductId is not null && card is null)
            {
                return (null, new(QuoteRules.Line(i, "productId"), "Stok kartı bulunamadı."));
            }

            if (card is not null)
            {
                if (QuoteRules.FactorOf(card, line.UnitId, factors) is not { } factor)
                {
                    return (null, new(QuoteRules.Line(i, "unitId"), "Bu ürün bu birimi kullanmıyor."));
                }

                if (StockQuantityRules.ToBase(line.Quantity, factor, card.BaseUnitAllowsFraction).Problem is { } wrongQuantity)
                {
                    return (null, new(QuoteRules.Line(i, "quantity"), wrongQuantity));
                }
            }

            if (!units.TryGetValue(line.UnitId, out var unitName))
            {
                return (null, new(QuoteRules.Line(i, "unitId"), line.UnitId == Guid.Empty ? "Birimi seçin." : "Birim bulunamadı."));
            }

            if (WrongOrderCard(line.ProductId, line.OrderProductId, line) is { } wrongTie)
            {
                return (null, new(QuoteRules.Line(i, "orderProductId"), wrongTie));
            }

            var main = Row(line.ProductId, line.OrderProductId, card, line.Code, line.BrandName, line.Description, line.DeliveryNote, line.Currency);
            (main.ListPrice, main.DiscountPercent, main.NetPrice, main.VatRate) =
                (line.ListPrice, QuoteMath.StoredDiscount(line.ListPrice, line.DiscountPercent, line.NetPrice), line.NetPrice, line.VatRate);
            (main.DiscountSource, main.DiscountSourceText) = (line.DiscountSource, line.DiscountSourceText);

            for (var j = 0; j < line.Alternatives!.Count; j++)
            {
                var other = line.Alternatives[j];
                var otherCard = other.ProductId is { } otherId ? products.GetValueOrDefault(otherId) : null;
                if (other.ProductId is not null && otherCard is null)
                {
                    return (null, new(QuoteRules.Alternative(i, j, "productId"), "Stok kartı bulunamadı."));
                }

                if (otherCard is not null)
                {
                    if (QuoteRules.FactorOf(otherCard, line.UnitId, factors) is not { } otherFactor)
                    {
                        return (null, new(QuoteRules.Alternative(i, j, "productId"), "Bu kart ana satırın birimini kullanmıyor."));
                    }

                    if (StockQuantityRules.ToBase(line.Quantity, otherFactor, otherCard.BaseUnitAllowsFraction).Problem is { } wrongForOther)
                    {
                        return (null, new(QuoteRules.Alternative(i, j, "productId"), $"Ana satırın miktarı bu karta uymuyor: {wrongForOther}"));
                    }
                }

                if (WrongOrderCard(other.ProductId, other.OrderProductId, line) is { } wrongOtherTie)
                {
                    return (null, new(QuoteRules.Alternative(i, j, "orderProductId"), wrongOtherTie));
                }

                var row = Row(other.ProductId, other.OrderProductId, otherCard, other.Code, other.BrandName, other.Description, other.DeliveryNote, other.Currency);
                (row.ListPrice, row.DiscountPercent, row.NetPrice, row.VatRate) =
                    (other.ListPrice, QuoteMath.StoredDiscount(other.ListPrice, other.DiscountPercent, other.NetPrice), other.NetPrice, other.VatRate);
                (row.DiscountSource, row.DiscountSourceText) = (other.DiscountSource, other.DiscountSourceText);
                row.MainLineId = main.Id;
            }

            QuoteLine Row(Guid? product, Guid? orderProduct, ProductInfo? info, string? code, string? brand, string description, string? deliveryNote, string currency)
            {
                var row = new QuoteLine
                {
                    Id = Guid.CreateVersion7(),
                    RevisionId = revisionId,
                    LineNo = rows.Count + 1,
                    ProductId = product,
                    OrderProductId = product is null ? orderProduct : null,
                    Code = info is null ? code : info.InternalCode,
                    BrandName = info is null ? brand : brands.GetValueOrDefault(info.BrandId),
                    Description = description,
                    Quantity = line.Quantity,
                    UnitId = line.UnitId,
                    UnitName = unitName,
                    Currency = currency,
                    DeliveryNote = deliveryNote,
                };
                rows.Add(row);
                return row;
            }
        }

        return (rows, null);
    }
}
