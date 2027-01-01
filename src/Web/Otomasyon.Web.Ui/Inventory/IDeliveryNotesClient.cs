using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>The names of the delivery screens, the same in the menu and on the pages.</summary>
public static class DeliveryTexts
{
    public const string Outgoing = "Gidecekler & Teslim";

    public const string Slips = "Teslim Fişleri";
}

/// <summary>Which slips the list shows: both kinds (default), of an order, or of a sale at the counter.</summary>
public enum DeliveryNoteSource
{
    All,
    Order,
    Counter,
}

/// <summary>One page of Teslim Fişleri.</summary>
public sealed record DeliveryNoteQuery(
    Guid? BranchId = null, Guid? PartyId = null, DeliveryNoteSource Source = DeliveryNoteSource.All, string? Code = null, DateOnly? From = null, DateOnly? To = null,
    int Skip = 0, int Take = 50, bool MissingRate = false)
{
    /// <summary>The API's word for <see cref="Source"/>; null for both.</summary>
    public string? SourceName => Source == DeliveryNoteSource.All ? null : Source.ToString().ToLowerInvariant();

    /// <summary>The filters as the Excel export reads them.</summary>
    public string? Filters() => ExcelQuery.Of(Conditions);

    public string ToQueryString() => ExcelQuery.Of([("skip", Skip), ("take", Take), .. Conditions])!;

    private (string, object?)[] Conditions =>
        [("branchId", BranchId), ("partyId", PartyId), ("source", SourceName), ("q", Code), ("from", From), ("to", To),
            ("missingRate", MissingRate ? true : null)];
}

/// <summary>The delivery slips of T2-04 (Teslim fişi) as the screens read them; a slip is written by the delivery or the sale itself.</summary>
public interface IDeliveryNotesClient
{
    Task<ApiResult<DeliveryNoteList>> ListAsync(DeliveryNoteQuery query, CancellationToken cancellationToken = default);

    Task<ApiResult<DeliveryNoteDetail>> GetAsync(Guid id);

    /// <summary>"Kur gir": the rates of a slip's foreign prices; answers with the slip as it is then. Sent again it writes nothing more.</summary>
    Task<ApiResult<DeliveryNoteDetail>> SetRatesAsync(Guid id, SetSlipRatesRequest request);
}
