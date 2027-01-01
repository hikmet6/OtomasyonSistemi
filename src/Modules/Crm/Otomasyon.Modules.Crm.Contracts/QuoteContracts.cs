using System.Text.Json.Serialization;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Crm.Contracts;

/// <summary>
/// One line of a quote as it was written (Teklif Satırı): <see cref="Code"/>, <see cref="BrandName"/> and <see cref="UnitName"/> are
/// what the card said then. On an alternative the quantity and the unit are its main line's.
/// </summary>
/// <param name="Id">The line; another one after every save of a draft.</param>
/// <param name="ProductId">The stock card; null for free text.</param>
/// <param name="OrderProductId">The card a free-text line was tied to for an order.</param>
/// <param name="NetPrice">Null only in a draft.</param>
/// <param name="CardIsPassive">Whether the card, or the one tied to it, is passive today: allowed in a quote, with a warning.</param>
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
    IReadOnlyList<QuoteLineInfo> Alternatives)
{
    private readonly ListValue<QuoteLineInfo> alternatives = new(Alternatives);

    public IReadOnlyList<QuoteLineInfo> Alternatives { get => alternatives.Items; init => alternatives = new(value); }

    /// <summary>
    /// What no order took of the line or its alternatives (Açık miktar), one that is pending counted as taken. Null on an alternative, and
    /// on every line of a draft or of a revision that a later one sent has ended: only the valid revision is ordered.
    /// </summary>
    public decimal? OpenQuantity { get; init; }

    /// <summary>The internal code of <see cref="OrderProductId"/> today.</summary>
    public string? OrderProductCode { get; init; }

    /// <summary>Where the discount came from when the line was written; never printed.</summary>
    public DiscountSource DiscountSource { get; init; }

    /// <summary>"Marka: SKF", as it was called then; null without a rule.</summary>
    public string? DiscountSourceText { get; init; }
}

/// <summary>One revision (R1, R2…) with its lines. A sent one never changes.</summary>
/// <param name="ValidUntil">Valid through this Istanbul day.</param>
/// <param name="ContactName">The person's name as it was when chosen. It belongs to the quote: whoever sees the quote sees it.</param>
/// <param name="InternalNote">Never printed.</param>
/// <param name="InfoRateUsd">For the TL equivalent on the screen only; it binds nobody and goes into no order.</param>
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
    byte[]? RowVersion)
{
    private readonly ListValue<QuoteLineInfo> lines = new(Lines);
    private readonly VersionBytes version = new(RowVersion);

    public IReadOnlyList<QuoteLineInfo> Lines { get => lines.Items; init => lines = new(value); }

    /// <summary>What the editor sends back as the version it opened.</summary>
    public byte[]? RowVersion { get => version.Bytes; init => version = new(value); }
}

/// <summary>A revision in the list of them; <see cref="SentAt"/> is null for a draft.</summary>
public sealed record QuoteRevisionHead(int No, DateOnly QuoteDate, DateOnly ValidUntil, DateTimeOffset? SentAt, string? SentByName);

/// <param name="CloseKind">How it was closed; only on <see cref="QuoteEventKind.Closed"/>, where it stays after a reopening.</param>
public sealed record QuoteEventInfo(
    QuoteEventKind Kind, DateTimeOffset At, string? ByName, int? RevisionNo, string? Note, QuoteCloseKind? CloseKind = null, QuoteLossReason? LossReason = null);

/// <summary>
/// A quote (Teklif) with its current revision, which is the last one, sent or not.
/// </summary>
/// <param name="Expired">Its days are over while something of it is open; said beside Kısmen siparişe döndü too.</param>
/// <param name="DraftRevisionNo">The draft open beside a sent revision ("R2 taslağı var"); null when there is none.</param>
/// <param name="CanChangeParty">Whether the customer may still be changed: no revision was ever sent and the quote is not closed.</param>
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
    byte[]? RowVersion)
{
    private readonly ListValue<QuoteRevisionHead> revisions = new(Revisions);
    private readonly ListValue<QuoteEventInfo> events = new(Events);
    private readonly ListValue<QuoteOrderInfo> orders = new([]);
    private readonly VersionBytes version = new(RowVersion);

    public IReadOnlyList<QuoteRevisionHead> Revisions { get => revisions.Items; init => revisions = new(value); }

    public IReadOnlyList<QuoteEventInfo> Events { get => events.Items; init => events = new(value); }

    /// <summary>The orders made of any revision, the oldest first.</summary>
    public IReadOnlyList<QuoteOrderInfo> Orders { get => orders.Items; init => orders = new(value); }

    /// <summary>Yarım kalan sipariş: until it is completed nothing else is done with the quote.</summary>
    [JsonIgnore]
    public QuoteOrderInfo? PendingOrder => Orders.FirstOrDefault(o => o.State == QuoteOrderState.Pending);

    /// <summary>The version of the quote itself, for closing, reopening, revising, ordering and tying a card; a draft is saved with its revision's.</summary>
    public byte[]? RowVersion { get => version.Bytes; init => version = new(value); }
}

/// <summary>
/// A line to save. On a card's line the code and the brand are the card's and what is sent is ignored; on a free-text line they
/// may be typed.
/// </summary>
/// <remarks>
/// <see cref="OrderProductId"/> is the card a free-text line is ordered as; send back what was read, or the line is untied. It is
/// ignored on a card's line. <see cref="DiscountSource"/> and its text are kept as sent beside a list price: the server works out no
/// discount when it saves.
/// </remarks>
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
    IReadOnlyList<SaveQuoteAlternative>? Alternatives = null,
    Guid? OrderProductId = null,
    DiscountSource DiscountSource = DiscountSource.None,
    string? DiscountSourceText = null);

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
    IReadOnlyList<SaveQuoteAlternative>? Alternatives = null,
    Guid? OrderProductId = null,
    DiscountSource DiscountSource = DiscountSource.None,
    string? DiscountSourceText = null);

/// <summary>The whole of a quote's draft: creates the quote, or replaces what its open draft says.</summary>
/// <remarks>
/// <see cref="IdempotencyKey"/> is required when creating: the same key with the same form answers the quote it made before, with
/// another form it is refused with 409. <see cref="RowVersion"/> is the version of the revision the editor opened; when the draft has
/// changed since, the save is refused with 409. From a caller who may not see the contact persons a null <see cref="ContactId"/>
/// leaves the person on the draft, unless the customer changes.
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

/// <summary>
/// Sends, revises or reopens a quote, or deletes its draft. The version is required: the revision's for sending and deleting, the
/// quote's own for the others. When it has changed since, the request is refused with 409; the same request of the same user sent
/// again after a lost answer does nothing twice and answers the quote as it stands.
/// </summary>
public sealed record QuoteActionRequest(byte[]? RowVersion);

/// <summary>Closes a quote; the version is the quote's own, as in <see cref="QuoteActionRequest"/>.</summary>
/// <param name="LossReason">Only with <see cref="QuoteCloseKind.Lost"/>, and not required there.</param>
public sealed record CloseQuoteRequest(QuoteCloseKind Kind, QuoteLossReason? LossReason = null, string? Note = null, byte[]? RowVersion = null);

/// <summary>What a new quote starts with (Teklif Ayarları).</summary>
public sealed record QuoteDefaults(int ValidityDays, decimal VatRate, string? PaymentTerms, string? DeliveryTerms);

/// <summary>Teklif Ayarları: what new quotes start with, and the general terms and bank details every PDF ends with.</summary>
/// <param name="ChangedAt">When it was last saved and by whom; null while it stands as it was installed.</param>
public sealed record QuoteSettingsInfo(
    int ValidityDays,
    decimal VatRate,
    string? PaymentTerms,
    string? DeliveryTerms,
    string? GeneralTerms,
    string? BankDetails,
    DateTimeOffset? ChangedAt = null,
    string? ChangedByName = null,
    byte[]? RowVersion = null)
{
    private readonly VersionBytes version = new(RowVersion);

    public byte[]? RowVersion { get => version.Bytes; init => version = new(value); }
}

/// <summary>Replaces the quote settings as a whole; refused with 409 when they changed since <see cref="RowVersion"/> was read.</summary>
public sealed record SaveQuoteSettingsRequest(
    int ValidityDays,
    decimal VatRate,
    string? PaymentTerms = null,
    string? DeliveryTerms = null,
    string? GeneralTerms = null,
    string? BankDetails = null,
    byte[]? RowVersion = null);

/// <summary>The longest texts and the most lines of a quote, for the boxes and the server alike.</summary>
public static class QuoteLimits
{
    /// <summary>The lines of a revision, the alternatives among them.</summary>
    public const int Lines = 200;

    public const int Subject = 200;
    public const int Terms = 500;

    /// <summary>The most days a new quote is valid by default.</summary>
    public const int ValidityDays = 365;

    /// <summary>The printed and the internal note, the note of a closing, and the general terms and bank details of the settings.</summary>
    public const int Notes = 2000;

    public const int Code = 60;
    public const int Description = 500;
    public const int Name = 100;
    public const int DeliveryNote = 100;

    /// <summary>What is typed for the note of an order; the quote's number stands in front of it.</summary>
    public const int OrderNote = 450;
}
