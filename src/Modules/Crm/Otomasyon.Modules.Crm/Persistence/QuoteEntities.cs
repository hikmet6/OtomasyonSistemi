using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Crm.Persistence;

/// <summary>A quote (Teklif); never deleted. What it says stands in its revisions.</summary>
internal sealed class Quote : IAuditable
{
    /// <summary>Made from the key of the form that wrote it.</summary>
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    public string Code { get; set; } = string.Empty;

    /// <summary>The customer's card, by id only: it belongs to the Parties module. Fixed once a revision was sent.</summary>
    public Guid PartyId { get; set; }

    /// <summary>The customer's title when the quote was last saved before its first sending.</summary>
    public string PartyTitle { get; set; } = string.Empty;

    /// <summary>The digest of the form that wrote it, so the same key with another form is refused.</summary>
    public byte[] RequestHash { get; set; } = [];

    public QuoteCloseKind? CloseKind { get; set; }

    public QuoteLossReason? LossReason { get; set; }

    public string? CloseNote { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }

    public Guid? ClosedBy { get; set; }

    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>What a quote says (Revizyon). A sent one is never written again; a quote has at most one that is not sent.</summary>
internal sealed class QuoteRevision : IAuditable
{
    public Guid Id { get; set; }

    public Guid QuoteId { get; set; }

    public int No { get; set; }

    public DateOnly QuoteDate { get; set; }

    /// <summary>Valid through this Istanbul day.</summary>
    public DateOnly ValidUntil { get; set; }

    public Guid? ContactId { get; set; }

    /// <summary>The person's name when he or she was chosen.</summary>
    public string? ContactName { get; set; }

    public string? Subject { get; set; }

    public string? PaymentTerms { get; set; }

    public string? DeliveryTerms { get; set; }

    public string? Notes { get; set; }

    /// <summary>Never printed.</summary>
    public string? InternalNote { get; set; }

    public bool ShowDiscount { get; set; }

    public decimal? InfoRateUsd { get; set; }

    public decimal? InfoRateEur { get; set; }

    public DateTimeOffset? SentAt { get; set; }

    public Guid? SentBy { get; set; }

    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>
/// A line of a revision. An alternative points to its main line and repeats that line's quantity and unit. Saving a draft writes
/// its lines anew. Once the revision is sent the database takes no change but of <see cref="OrderProductId"/>: a new column belongs
/// into its trigger too.
/// </summary>
internal sealed class QuoteLine
{
    public Guid Id { get; set; }

    public Guid RevisionId { get; set; }

    /// <summary>The place in the whole document: a main line, its alternatives, the next main line.</summary>
    public int LineNo { get; set; }

    public Guid? MainLineId { get; set; }

    /// <summary>The stock card, by id only: it belongs to the Catalog module. Null for free text.</summary>
    public Guid? ProductId { get; set; }

    /// <summary>The card's internal code when it was saved, or what was typed beside a free text.</summary>
    public string? Code { get; set; }

    public string Description { get; set; } = string.Empty;

    public string? BrandName { get; set; }

    public decimal Quantity { get; set; }

    public Guid UnitId { get; set; }

    public string UnitName { get; set; } = string.Empty;

    public decimal? ListPrice { get; set; }

    public decimal? DiscountPercent { get; set; }

    /// <summary>Null only in a draft.</summary>
    public decimal? NetPrice { get; set; }

    public string Currency { get; set; } = string.Empty;

    public decimal VatRate { get; set; }

    public string? DeliveryNote { get; set; }

    /// <summary>The card a free-text line is tied to for an order.</summary>
    public Guid? OrderProductId { get; set; }

    /// <summary>Where the discount came from, and what that was called then; never printed.</summary>
    public DiscountSource DiscountSource { get; set; }

    public string? DiscountSourceText { get; set; }

    /// <summary>The line as it is, for a new revision.</summary>
    public QuoteLine Copy() => (QuoteLine)MemberwiseClone();
}

/// <summary>The history of a quote; rows are only added.</summary>
internal sealed class QuoteEvent
{
    /// <summary>Counted by the database, so it is the order things happened in.</summary>
    public long Id { get; set; }

    public Guid QuoteId { get; set; }

    public QuoteEventKind Kind { get; set; }

    public int? RevisionNo { get; set; }

    public string? Note { get; set; }

    /// <summary>How it was closed: the quote itself forgets it when it is reopened.</summary>
    public QuoteCloseKind? CloseKind { get; set; }

    public QuoteLossReason? LossReason { get; set; }

    /// <summary>The digest of the request that did it, so the same one sent again does nothing twice. Null on Created, whose key is the quote's.</summary>
    public byte[]? RequestHash { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }
}

/// <summary>
/// The PDF of a sent revision, byte for byte as the customer got it (ADR 0031). Written in the transaction that sends the revision;
/// the database refuses every later change.
/// </summary>
internal sealed class QuoteFile
{
    public Guid RevisionId { get; set; }

    public byte[] Content { get; set; } = [];
}

/// <summary>What new quotes start with and what every PDF ends with (Teklif Ayarları); one row of the company. The company's own data is Organization's.</summary>
internal sealed class QuoteSettings : IAuditable
{
    public Guid CompanyId { get; set; }

    public int ValidityDays { get; set; }

    public decimal VatRate { get; set; }

    public string? PaymentTerms { get; set; }

    public string? DeliveryTerms { get; set; }

    public string? GeneralTerms { get; set; }

    public string? BankDetails { get; set; }

    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}
