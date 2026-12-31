namespace Otomasyon.Modules.Crm.Contracts;

/// <summary>
/// One line of a quote as it was written (Teklif Satırı): <see cref="Code"/>, <see cref="BrandName"/> and <see cref="UnitName"/> are
/// what the card said then. On an alternative the quantity and the unit are its main line's.
/// </summary>
/// <param name="Id">The line; another one after every save of a draft.</param>
/// <param name="ProductId">The stock card; null for free text.</param>
/// <param name="OrderProductId">The card a free-text line was tied to for an order.</param>
/// <param name="NetPrice">Null only in a draft.</param>
/// <param name="CardIsPassive">Whether the card is passive today: allowed in a quote, with a warning.</param>
public sealed record QuoteLineInfo(
    Guid Id,
    Guid? ProductId,
    string? Code,
    string Description,
    string? BrandName,
    decimal Quantity,
    Guid UnitId,
    string UnitName,
    decimal? ListPrice,
    decimal? DiscountPercent,
    decimal? NetPrice,
    string Currency,
    decimal VatRate,
    string? DeliveryNote,
    Guid? OrderProductId,
    bool CardIsPassive,
    IReadOnlyList<QuoteLineInfo> Alternatives);

/// <summary>One revision (R1, R2…) with its lines. A sent one never changes.</summary>
/// <param name="ValidUntil">Valid through this Istanbul day.</param>
/// <param name="ContactName">The person's name as it was when chosen.</param>
/// <param name="InternalNote">Never printed.</param>
/// <param name="InfoRateUsd">For the TL equivalent on the screen only; it binds nobody and goes into no order.</param>
/// <param name="RowVersion">What the editor sends back as the version it opened.</param>
public sealed record QuoteRevisionInfo(
    Guid QuoteId,
    int No,
    DateOnly QuoteDate,
    DateOnly ValidUntil,
    Guid? ContactId,
    string? ContactName,
    string? Subject,
    string? PaymentTerms,
    string? DeliveryTerms,
    string? Notes,
    string? InternalNote,
    bool ShowDiscount,
    decimal? InfoRateUsd,
    decimal? InfoRateEur,
    DateTimeOffset? SentAt,
    string? SentByName,
    IReadOnlyList<QuoteLineInfo> Lines,
    byte[] RowVersion);

/// <summary>A revision in the list of them; <see cref="SentAt"/> is null for a draft.</summary>
public sealed record QuoteRevisionHead(int No, DateOnly QuoteDate, DateOnly ValidUntil, DateTimeOffset? SentAt, string? SentByName);

public sealed record QuoteEventInfo(QuoteEventKind Kind, DateTimeOffset At, string? ByName, int? RevisionNo, string? Note);

/// <summary>
/// A quote (Teklif) with its current revision, which is the last one, sent or not.
/// </summary>
/// <param name="Expired">Its days are over while something of it is open; said beside Kısmen siparişe döndü too.</param>
/// <param name="DraftRevisionNo">The draft open beside a sent revision ("R2 taslağı var"); null when there is none.</param>
/// <param name="CanChangeParty">Whether the customer may still be changed: no revision was ever sent.</param>
/// <param name="RowVersion">The version of the quote itself, for closing, reopening and revising; a draft is saved with its revision's.</param>
public sealed record QuoteDetail(
    Guid Id,
    string Code,
    Guid PartyId,
    string PartyTitle,
    QuoteStatus Status,
    bool Expired,
    int? DraftRevisionNo,
    bool CanChangeParty,
    QuoteCloseKind? CloseKind,
    QuoteLossReason? LossReason,
    string? CloseNote,
    DateTimeOffset? ClosedAt,
    string? ClosedByName,
    DateTimeOffset CreatedAt,
    string? CreatedByName,
    QuoteRevisionInfo Current,
    IReadOnlyList<QuoteRevisionHead> Revisions,
    IReadOnlyList<QuoteEventInfo> Events,
    byte[] RowVersion);

/// <summary>
/// A line to save. On a card's line the code and the brand are the card's and what is sent is ignored; on a free-text line they
/// may be typed.
/// </summary>
public sealed record SaveQuoteLine(
    Guid? ProductId,
    string Description,
    decimal Quantity,
    Guid UnitId,
    string Currency,
    decimal VatRate,
    decimal? ListPrice = null,
    decimal? DiscountPercent = null,
    decimal? NetPrice = null,
    string? DeliveryNote = null,
    string? Code = null,
    string? BrandName = null,
    IReadOnlyList<SaveQuoteAlternative>? Alternatives = null);

/// <summary>What is offered instead of its main line (Alternatif Kalem), in that line's quantity and unit.</summary>
/// <param name="Alternatives">Always refused when filled: an alternative has none of its own.</param>
public sealed record SaveQuoteAlternative(
    Guid? ProductId,
    string Description,
    string Currency,
    decimal VatRate,
    decimal? ListPrice = null,
    decimal? DiscountPercent = null,
    decimal? NetPrice = null,
    string? DeliveryNote = null,
    string? Code = null,
    string? BrandName = null,
    IReadOnlyList<SaveQuoteAlternative>? Alternatives = null);

/// <summary>The whole of a quote's draft: creates the quote, or replaces what its open draft says.</summary>
/// <remarks>
/// <see cref="IdempotencyKey"/> is required when creating: the same key with the same form answers the quote it made before, with
/// another form it is refused with 409. <see cref="RowVersion"/> is the version of the revision the editor opened; when the draft has
/// changed since, the save is refused with 409.
/// </remarks>
public sealed record SaveQuoteRequest(
    Guid PartyId,
    DateOnly QuoteDate,
    DateOnly ValidUntil,
    IReadOnlyList<SaveQuoteLine>? Lines = null,
    Guid? ContactId = null,
    string? Subject = null,
    string? PaymentTerms = null,
    string? DeliveryTerms = null,
    string? Notes = null,
    string? InternalNote = null,
    bool ShowDiscount = false,
    decimal? InfoRateUsd = null,
    decimal? InfoRateEur = null,
    byte[]? RowVersion = null,
    string? IdempotencyKey = null);

/// <summary>What a new quote starts with (Teklif Ayarları).</summary>
public sealed record QuoteDefaults(int ValidityDays, decimal VatRate, string? PaymentTerms, string? DeliveryTerms);

/// <summary>The longest texts and the most lines of a quote, for the boxes and the server alike.</summary>
public static class QuoteLimits
{
    /// <summary>The lines of a revision, the alternatives among them.</summary>
    public const int Lines = 200;

    public const int Subject = 200;
    public const int Terms = 500;
    public const int Notes = 2000;
    public const int Code = 60;
    public const int Description = 500;
    public const int Name = 100;
    public const int DeliveryNote = 100;
}
