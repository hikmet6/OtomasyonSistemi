using System.Globalization;
using Otomasyon.Modules.Inventory.Contracts;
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
    int Skip = 0, int Take = 50)
{
    /// <summary>The API's word for <see cref="Source"/>; null for both.</summary>
    public string? SourceName => Source == DeliveryNoteSource.All ? null : Source.ToString().ToLowerInvariant();

    public string ToQueryString()
    {
        var parts = new List<string> { $"skip={Skip}", $"take={Take}" };
        if (BranchId is { } branch)
        {
            parts.Add($"branchId={branch}");
        }

        if (PartyId is { } party)
        {
            parts.Add($"partyId={party}");
        }

        if (SourceName is { } source)
        {
            parts.Add($"source={source}");
        }

        if (!string.IsNullOrWhiteSpace(Code))
        {
            parts.Add($"q={Uri.EscapeDataString(Code.Trim())}");
        }

        if (From is { } from)
        {
            parts.Add($"from={from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
        }

        if (To is { } to)
        {
            parts.Add($"to={to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
        }

        return string.Join("&", parts);
    }
}

/// <summary>The delivery slips of T2-04 (Teslim fişi) as the screens read them; a slip is written by the delivery or the sale itself.</summary>
public interface IDeliveryNotesClient
{
    Task<ApiResult<DeliveryNoteList>> ListAsync(DeliveryNoteQuery query, CancellationToken cancellationToken = default);

    Task<ApiResult<DeliveryNoteDetail>> GetAsync(Guid id);
}
