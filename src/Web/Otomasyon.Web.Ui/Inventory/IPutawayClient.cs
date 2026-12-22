using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>Which putaway lists Raflama Listeleri shows: open (default), closed, or all.</summary>
public enum PutawayState
{
    Open,
    Closed,
    All,
}

/// <summary>One page of Raflama Listeleri (the list or Ayrıntılı Liste: the same filters).</summary>
public sealed record PutawayListQuery(
    PutawayState State = PutawayState.Open, Guid? BranchId = null, Guid? ProductId = null, string? Code = null, int Skip = 0, int Take = 50)
{
    public string ToQueryString()
    {
        var parts = new List<string> { $"state={State.ToString().ToLowerInvariant()}", $"skip={Skip}", $"take={Take}" };
        if (BranchId is { } branch)
        {
            parts.Add($"branchId={branch}");
        }

        if (ProductId is { } product)
        {
            parts.Add($"productId={product}");
        }

        if (!string.IsNullOrWhiteSpace(Code))
        {
            parts.Add($"q={Uri.EscapeDataString(Code.Trim())}");
        }

        return string.Join("&", parts);
    }
}

/// <summary>Turkish texts of the putaway screens.</summary>
public static class PutawayTexts
{
    public const string NoOperate = "Bu lokasyonda raflama yetkiniz yok.";

    public const string CountedShelf = "Sayımdaki rafa raflama yapılamaz; başka bir raf seçin.";

    /// <summary>What a list that has just closed says.</summary>
    public static string ClosedNotice(PutawayCloseKind? kind) => kind switch
    {
        PutawayCloseKind.Completed => "Liste tamamlandı.",
        PutawayCloseKind.NothingLeft => "Liste kapandı: Gelenler'de mal kalmadı.",
        _ => "Liste kapatıldı.",
    };

    /// <summary>The badge of a goods receipt whose goods left Gelenler (K7).</summary>
    public const string Shelved = "Raflandı";

    /// <summary>The button of a goods receipt whose goods wait in Gelenler (K7).</summary>
    public const string NewForReceipt = "Raflama listesi oluştur";

    /// <summary>
    /// The address of a new list for a source document at the document's location
    /// (<c>/raflama/yeni?kaynakTuru=4&amp;kaynakNo=…&amp;lokasyon=…</c>).
    /// </summary>
    public static string NewFor(DocumentRef source, Guid branchId) =>
        $"/raflama/yeni?kaynakTuru={(int)source.Kind}&kaynakNo={source.Id}&lokasyon={branchId}";
}

/// <summary>
/// The putaway API of T2-02 (Raflama listesi) as the screens use it. Every call returns a result instead of throwing; a
/// write answers with the list as it now stands.
/// </summary>
public interface IPutawayClient
{
    Task<ApiResult<IncomingGoods>> GetIncomingAsync(Guid branchId, DocumentRef? source = null);

    Task<ApiResult<PutawayDetail>> OpenAsync(OpenPutawayRequest request);

    Task<ApiResult<PutawayListPage>> ListAsync(PutawayListQuery query, CancellationToken cancellationToken = default);

    Task<ApiResult<PutawayLinePage>> ListLinesAsync(PutawayListQuery query, CancellationToken cancellationToken = default);

    Task<ApiResult<PutawaySummary>> GetSummaryAsync(Guid? branchId);

    Task<ApiResult<PutawayDetail>> GetAsync(Guid id);

    Task<ApiResult<ShelveResult>> ShelveAsync(Guid id, Guid lineId, ShelveRequest request);

    Task<ApiResult<PutawayDetail>> CloseAsync(Guid id, ClosePutawayRequest request);
}
