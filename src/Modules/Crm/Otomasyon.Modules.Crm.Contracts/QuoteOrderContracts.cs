using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Crm.Contracts;

/// <summary>
/// Turns lines of a quote's valid revision into a customer order (Siparişe çevir). The same key with the same form answers what it
/// did before, with another form it is refused with 409. A refused line is named by its place here, as <c>lines[2].quantity</c>.
/// </summary>
/// <param name="RowVersion">
/// The quote's own. A refusal may move it too, so the quote is read again after every answer that is not 200; the key stays as long as
/// the form does.
/// </param>
/// <param name="BranchId">The location of the order.</param>
/// <param name="Urgent">Acil.</param>
/// <param name="Note">Written behind the quote's number in the note of the order; at most <see cref="QuoteLimits.OrderNote"/>.</param>
public sealed record OrderQuoteRequest(
    string? IdempotencyKey,
    byte[]? RowVersion,
    Guid BranchId,
    IReadOnlyList<OrderQuoteLine>? Lines,
    DateOnly? DeliveryDate = null,
    bool Urgent = false,
    string? Note = null);

/// <param name="LineId">The main line or one of its alternatives: one of a group.</param>
/// <param name="Quantity">In the line's unit; at most what is open of the group (<see cref="QuoteLineInfo.OpenQuantity"/>).</param>
public sealed record OrderQuoteLine(Guid LineId, decimal Quantity);

/// <summary>Ties a free-text line of the sent revision to the card it is ordered as; in a draft the card is saved with the line.</summary>
/// <param name="ProductId">Null unties it.</param>
/// <param name="RowVersion">The quote's own.</param>
public sealed record TieQuoteLineRequest(Guid? ProductId, byte[]? RowVersion);

public enum QuoteOrderState
{
    /// <summary>Yarım kalan sipariş: it was cut before its end and is completed with "Tamamla".</summary>
    Pending = 1,

    Open = 2,

    /// <summary>Delivered in full.</summary>
    Closed = 3,

    /// <summary>What it took of the quote does not become open again.</summary>
    Cancelled = 4,
}

/// <summary>An order made of a quote.</summary>
/// <param name="Id">Of the conversion, for completing it; the order's own is <see cref="OrderId"/>.</param>
/// <param name="OrderId">Null while it is pending.</param>
/// <param name="Note">The whole note of the order, the quote's number in front.</param>
public sealed record QuoteOrderInfo(
    Guid Id,
    int RevisionNo,
    QuoteOrderState State,
    Guid? OrderId,
    string? OrderCode,
    Guid BranchId,
    DateOnly? DeliveryDate,
    bool Urgent,
    string? Note,
    DateTimeOffset CreatedAt,
    string? CreatedByName,
    IReadOnlyList<QuoteOrderLineInfo> Lines)
{
    private readonly ListValue<QuoteOrderLineInfo> lines = new(Lines);

    public IReadOnlyList<QuoteOrderLineInfo> Lines { get => lines.Items; init => lines = new(value); }
}

/// <summary>What an order took of a line, in the line's unit and at its net price.</summary>
public sealed record QuoteOrderLineInfo(Guid LineId, Guid ProductId, decimal Quantity, decimal UnitPrice, string Currency)
{
    /// <summary>The code on the line of the quote, which may be of an older revision; null on free text without one.</summary>
    public string? Code { get; init; }

    public string Description { get; init; } = string.Empty;

    public string UnitName { get; init; } = string.Empty;
}
