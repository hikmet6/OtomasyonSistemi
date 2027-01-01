using MudBlazor;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.Web.Ui.Crm;

/// <summary>Turkish texts of the company card's contact persons and activities, and of the quotes.</summary>
public static class CrmTexts
{
    /// <summary>Under every free text about a person or a company (KVKK).</summary>
    public const string SensitiveHint = "Sağlık, din, siyasi görüş gibi hassas kişisel bilgileri yazmayın.";

    /// <summary>The one place that writes the address of a company card.</summary>
    public static string CardAddress(Guid partyId) => $"/cari-kartlar/{partyId}";

    /// <summary>The one place that writes the address of a quote.</summary>
    public static string QuoteAddress(Guid quoteId) => $"/teklifler/{quoteId}";

    /// <summary>The list of the quotes.</summary>
    public const string QuotesAddress = "/teklifler";

    /// <summary>The mark in the editor's address that it is opened to mend what kept the quote from being sent.</summary>
    public const string ForSending = "gonder";

    public static string QuoteEditAddress(Guid quoteId) => $"{QuoteAddress(quoteId)}/duzenle";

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

    public static string EventOf(QuoteEventKind kind) => kind switch
    {
        QuoteEventKind.Created => "Oluşturuldu",
        QuoteEventKind.Sent => "Gönderildi",
        QuoteEventKind.RevisionOpened => "Revizyon açıldı",
        QuoteEventKind.RevisionDiscarded => "Revizyon taslağı silindi",
        QuoteEventKind.Closed => "Kapatıldı",
        QuoteEventKind.Reopened => "Yeniden açıldı",
        QuoteEventKind.CardTied => "Satıra stok kartı bağlandı",
        QuoteEventKind.Ordered => "Siparişe döndü",
        _ => string.Empty,
    };

    public static Color ColorOf(QuoteStatus status) => status switch
    {
        QuoteStatus.Sent => Color.Info,
        QuoteStatus.Expired or QuoteStatus.Lost => Color.Error,
        QuoteStatus.PartlyOrdered => Color.Warning,
        QuoteStatus.Ordered => Color.Success,
        _ => Color.Default,
    };

    /// <summary>"1.234,50 TL": an amount, always with two decimals.</summary>
    public static string Money(decimal amount, string currency) =>
        $"{amount.ToString("#,##0.00", OperationTexts.Turkish)} {OperationTexts.CurrencySymbol(currency)}";

    /// <summary>"%20", "%12,5".</summary>
    public static string Percent(decimal percent) => $"%{percent.ToString("0.##", OperationTexts.Turkish)}";

    /// <summary>What is said under a TL equivalent, with the rates it was made with.</summary>
    public static string TlEquivalentNote(QuoteTlEquivalent equivalent) =>
        $"{string.Join(", ", equivalent.Rates.Select(r => $"1 {r.Currency} = {r.Rate.ToString("0.00####", OperationTexts.Turkish)} TL"))}; "
        + "bilgi amaçlıdır; bağlayıcı kur fatura günündeki kurdur.";

    public static string KindOf(ActivityKind kind) => kind switch
    {
        ActivityKind.Phone => "Telefon",
        ActivityKind.Visit => "Ziyaret",
        ActivityKind.Email => "E-posta",
        ActivityKind.Note => "Not",
        _ => string.Empty,
    };

    public static string IconOf(ActivityKind kind) => kind switch
    {
        ActivityKind.Phone => Icons.Material.Filled.Phone,
        ActivityKind.Visit => Icons.Material.Filled.DirectionsWalk,
        ActivityKind.Email => Icons.Material.Filled.Email,
        _ => Icons.Material.Filled.Notes,
    };

    /// <summary>Who wrote the record, and who changed it when: "Ayşe Kaya · düzenlendi: Ali Veli, 03.01.2027 10:15".</summary>
    public static string WrittenBy(ActivityInfo activity)
    {
        var written = activity.CreatedByName ?? "—";
        if (activity.UpdatedAt is not { } at)
        {
            return written;
        }

        return $"{written} · düzenlendi: {(activity.UpdatedByName is { } who ? who + ", " : string.Empty)}{OperationTexts.Time(at)}";
    }

    public static string LossReasonOf(QuoteLossReason reason) => reason switch
    {
        QuoteLossReason.Price => "Fiyat",
        QuoteLossReason.DeliveryTime => "Teslim süresi",
        QuoteLossReason.OutOfStock => "Stok yok",
        QuoteLossReason.Other => "Diğer",
        _ => string.Empty,
    };

    /// <summary>"Kaybedildi · neden: Fiyat": how a quote was closed.</summary>
    public static string ClosingOf(QuoteCloseKind kind, QuoteLossReason? reason) =>
        $"{StatusOf(kind == QuoteCloseKind.Lost ? QuoteStatus.Lost : QuoteStatus.Closed)}{(reason is { } why ? $" · neden: {LossReasonOf(why)}" : null)}";

    /// <summary>A line of the history with the revision it was about: "R2: Gönderildi".</summary>
    public static string EventOf(QuoteEventInfo happened) => happened switch
    {
        { Kind: QuoteEventKind.Closed, CloseKind: { } kind } => ClosingOf(kind, happened.LossReason),
        { Kind: QuoteEventKind.Created or QuoteEventKind.Closed or QuoteEventKind.Reopened } or { RevisionNo: null } => EventOf(happened.Kind),
        _ => $"R{happened.RevisionNo}: {EventOf(happened.Kind)}",
    };

    /// <summary>
    /// A refusal as a window says it that has read the quote again by itself: the server's "…değiştirildi; yeniden açın." would send the user
    /// away from what the window kept.
    /// </summary>
    public static string WithoutReopening(string refusal) => refusal.Replace("; yeniden açın.", ".", StringComparison.Ordinal);

    public static string OrderStateOf(QuoteOrderState state) => state switch
    {
        QuoteOrderState.Pending => "Yarım kalan sipariş",
        QuoteOrderState.Open => "Açık",
        QuoteOrderState.Closed => "Teslim edildi",
        QuoteOrderState.Cancelled => "İptal edildi",
        _ => string.Empty,
    };
}
