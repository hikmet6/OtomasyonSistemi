using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Web.Ui.Excel;

namespace Otomasyon.Web.Ui.Crm;

/// <summary>The states of the quote list as the chips and the addresses name them.</summary>
public static class QuoteListScreen
{
    public const string Title = "Teklifler";
    public const string Path = "/teklifler";

    /// <summary>The chips in their order, each with the name its address carries (<c>?durum=suresi-dolan</c>).</summary>
    public static IReadOnlyList<(QuoteListState State, string Name, string Text)> States { get; } =
    [
        (QuoteListState.Open, "acik", "Açık"),
        (QuoteListState.Draft, "taslak", CrmTexts.StatusOf(QuoteStatus.Draft)),
        (QuoteListState.Sent, "gonderildi", CrmTexts.StatusOf(QuoteStatus.Sent)),
        (QuoteListState.Expired, "suresi-dolan", CrmTexts.StatusOf(QuoteStatus.Expired)),
        (QuoteListState.PartlyOrdered, "kismen", CrmTexts.StatusOf(QuoteStatus.PartlyOrdered)),
        (QuoteListState.Ordered, "siparise-dondu", CrmTexts.StatusOf(QuoteStatus.Ordered)),
        (QuoteListState.Lost, "kaybedildi", CrmTexts.StatusOf(QuoteStatus.Lost)),
        (QuoteListState.Closed, "kapatildi", CrmTexts.StatusOf(QuoteStatus.Closed)),
        (QuoteListState.All, "tumu", "Tümü"),
    ];

    /// <summary>The list in this state, of one customer when it names one.</summary>
    public static string Address(QuoteListState state, Guid? partyId = null) =>
        $"{Path}?{ExcelQuery.Of(("durum", States.First(s => s.State == state).Name), ("cari", partyId))}";

    /// <summary>The state an address names; Açık for none or an unknown name.</summary>
    public static QuoteListState FromAddress(string? name) =>
        States.Where(s => s.Name == name).Select(s => (QuoteListState?)s.State).FirstOrDefault() ?? QuoteListState.Open;
}

/// <summary>One page of the quotes under these filters.</summary>
/// <param name="Text">In the number, the subject or the customer's title.</param>
/// <param name="PreparedBy">Hazırlayan.</param>
public sealed record QuoteListQuery(
    QuoteListState State = QuoteListState.Open, string? Text = null, Guid? PartyId = null, Guid? PreparedBy = null, DateOnly? From = null, DateOnly? To = null,
    int Skip = 0, int Take = QuoteListLimits.PageSize)
{
    /// <summary>The filters as the Excel export reads them.</summary>
    public string? Filters() => ExcelQuery.Of(Conditions);

    public string ToQueryString() => ExcelQuery.Of([("skip", Skip), ("take", Take), .. Conditions])!;

    private (string, object?)[] Conditions =>
        [("state", State), ("q", Text), ("partyId", PartyId), ("preparedBy", PreparedBy), ("from", From), ("to", To)];
}
