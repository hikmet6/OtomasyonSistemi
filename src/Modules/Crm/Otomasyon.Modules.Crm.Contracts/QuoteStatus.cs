namespace Otomasyon.Modules.Crm.Contracts;

/// <summary>Where a quote stands. Never stored: <see cref="QuoteStatuses.Of"/> derives it.</summary>
public enum QuoteStatus
{
    /// <summary>Taslak: never sent.</summary>
    Draft = 1,

    /// <summary>Gönderildi.</summary>
    Sent = 2,

    /// <summary>Süresi doldu.</summary>
    Expired = 3,

    /// <summary>Kısmen siparişe döndü.</summary>
    PartlyOrdered = 4,

    /// <summary>Siparişe döndü.</summary>
    Ordered = 5,

    /// <summary>Kaybedildi.</summary>
    Lost = 6,

    /// <summary>Kapatıldı.</summary>
    Closed = 7,
}

/// <summary>How a quote was closed. Stored: never renumber.</summary>
public enum QuoteCloseKind
{
    /// <summary>Kaybedildi.</summary>
    Lost = 1,

    /// <summary>Kapatıldı.</summary>
    Closed = 2,
}

/// <summary>Why a quote was lost. Stored: never renumber.</summary>
public enum QuoteLossReason
{
    Price = 1,
    DeliveryTime = 2,
    OutOfStock = 3,
    Other = 4,
}

/// <summary>What happened to a quote. Stored: never renumber.</summary>
public enum QuoteEventKind
{
    Created = 1,
    Sent = 2,
    RevisionOpened = 3,
    RevisionDiscarded = 4,
    Closed = 5,
    Reopened = 6,
    CardTied = 7,
    Ordered = 8,
}

/// <summary>What the status is made of.</summary>
/// <param name="CloseKind">Null while the quote is open.</param>
/// <param name="ValidUntil">The last valid day of the valid revision (the last one sent); null when none was ever sent.</param>
/// <param name="HasOrders">Whether an order was made of any revision.</param>
/// <param name="HasOpenQuantity">Whether the valid revision still has a quantity no order took.</param>
public sealed record QuoteFacts(QuoteCloseKind? CloseKind, DateOnly? ValidUntil, bool HasOrders, bool HasOpenQuantity);

public static class QuoteStatuses
{
    /// <summary>The status on the Istanbul day <paramref name="today"/>.</summary>
    public static QuoteStatus Of(QuoteFacts facts, DateOnly today) =>
        facts.CloseKind == QuoteCloseKind.Lost ? QuoteStatus.Lost
        : facts.CloseKind is not null ? QuoteStatus.Closed
        : facts.ValidUntil is null ? QuoteStatus.Draft
        : facts.HasOrders ? facts.HasOpenQuantity ? QuoteStatus.PartlyOrdered : QuoteStatus.Ordered
        : facts.ValidUntil < today ? QuoteStatus.Expired
        : QuoteStatus.Sent;

    /// <summary>
    /// Whether its days are over while something of it is still open: the mark beside Kısmen siparişe döndü. A fully ordered or
    /// closed quote does not expire.
    /// </summary>
    public static bool IsExpired(QuoteFacts facts, DateOnly today) =>
        facts.ValidUntil < today && Of(facts, today) is QuoteStatus.Expired or QuoteStatus.PartlyOrdered;
}
