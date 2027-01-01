using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Crm.Contracts;

/// <summary>Which quotes the list shows: all, those somebody may still act on, or those of one <see cref="QuoteStatus"/>, by its number.</summary>
public enum QuoteListState
{
    All = 0,
    Draft = QuoteStatus.Draft,
    Sent = QuoteStatus.Sent,
    Expired = QuoteStatus.Expired,
    PartlyOrdered = QuoteStatus.PartlyOrdered,
    Ordered = QuoteStatus.Ordered,
    Lost = QuoteStatus.Lost,
    Closed = QuoteStatus.Closed,

    /// <summary>Açık: neither closed nor ordered in full.</summary>
    Open = 100,
}

public static class QuoteListStates
{
    /// <summary>The statuses the state shows: every quote has exactly one.</summary>
    public static IReadOnlyList<QuoteStatus> StatusesOf(QuoteListState state) => state switch
    {
        QuoteListState.All => Enum.GetValues<QuoteStatus>(),
        QuoteListState.Open => [QuoteStatus.Draft, QuoteStatus.Sent, QuoteStatus.Expired, QuoteStatus.PartlyOrdered],
        _ => [(QuoteStatus)state],
    };
}

/// <summary>What a quote comes to in one currency; a row never adds two of them.</summary>
/// <param name="Base">KDV matrahı.</param>
/// <param name="Grand">Genel toplam.</param>
public sealed record QuoteAmount(string Currency, decimal Base, decimal Grand);

/// <summary>
/// A quote in the list. What it says is its valid revision's, the one the customer holds and the status speaks of: the last one sent,
/// or the draft of a quote that was never sent.
/// </summary>
/// <param name="Expired">As in <see cref="QuoteDetail.Expired"/>.</param>
/// <param name="DraftRevisionNo">As in <see cref="QuoteDetail.DraftRevisionNo"/>.</param>
/// <param name="CreatedByName">Hazırlayan.</param>
/// <param name="Amounts">In the order of <see cref="QuoteMath.Currencies"/>; empty while nothing has a price.</param>
public sealed record QuoteListItem(
    Guid Id,
    string Code,
    int RevisionNo,
    DateOnly QuoteDate,
    DateOnly ValidUntil,
    Guid PartyId,
    string PartyTitle,
    string? Subject,
    QuoteStatus Status,
    bool Expired,
    int? DraftRevisionNo,
    QuoteLossReason? LossReason,
    string? CreatedByName,
    IReadOnlyList<QuoteAmount> Amounts)
{
    private readonly ListValue<QuoteAmount> amounts = new(Amounts);

    public IReadOnlyList<QuoteAmount> Amounts { get => amounts.Items; init => amounts = new(value); }
}

/// <param name="Total">All that match, shown or not.</param>
public sealed record QuoteListPage(IReadOnlyList<QuoteListItem> Items, int Total);

/// <summary>How many quotes of a customer have this status; a status without one is not in the answer.</summary>
public sealed record QuoteStatusCount(QuoteStatus Status, int Count);

/// <summary>Somebody who wrote a quote (Hazırlayan), for the filter.</summary>
public sealed record QuotePreparer(Guid Id, string Name);

public static class QuoteListLimits
{
    public const int PageSize = 50;
    public const int MaxPageSize = 200;
}

/// <summary>The Turkish words of a quote that the screens and the Excel file both say.</summary>
public static class QuoteTexts
{
    /// <summary>The refusal of an action on a quote that is no longer as the caller saw it. A window that reads the quote again knows it by this text.</summary>
    public const string ChangedMeanwhile = "Teklif bu arada değişti; son haline bakıp yeniden deneyin.";

    public static string StatusOf(QuoteStatus status) => status switch
    {
        QuoteStatus.Draft => "Taslak",
        QuoteStatus.Sent => "Gönderildi",
        QuoteStatus.Expired => "Süresi doldu",
        QuoteStatus.PartlyOrdered => "Kısmen siparişe döndü",
        QuoteStatus.Ordered => "Siparişe döndü",
        QuoteStatus.Lost => "Kaybedildi",
        QuoteStatus.Closed => "Kapatıldı",
        _ => string.Empty,
    };

    public static string LossReasonOf(QuoteLossReason reason) => reason switch
    {
        QuoteLossReason.Price => "Fiyat",
        QuoteLossReason.DeliveryTime => "Teslim süresi",
        QuoteLossReason.OutOfStock => "Stok yok",
        QuoteLossReason.Other => "Diğer",
        _ => string.Empty,
    };
}
