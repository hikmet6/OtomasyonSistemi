using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>Which pick lists Toplama shows: open (default), closed, or all.</summary>
public enum PickListState
{
    Open,
    Closed,
    All,
}

/// <summary>One page of Toplama (the list or Ayrıntılı Liste: the same filters); <see cref="Code"/> finds a list's or an order's number.</summary>
public sealed record PickListQuery(PickListState State = PickListState.Open, Guid? BranchId = null, string? Code = null, int Skip = 0, int Take = 50)
{
    public string ToQueryString()
    {
        var parts = new List<string> { $"state={State.ToString().ToLowerInvariant()}", $"skip={Skip}", $"take={Take}" };
        if (BranchId is { } branch)
        {
            parts.Add($"branchId={branch}");
        }

        if (!string.IsNullOrWhiteSpace(Code))
        {
            parts.Add($"q={Uri.EscapeDataString(Code.Trim())}");
        }

        return string.Join("&", parts);
    }
}

/// <summary>Turkish texts of the pick list screens.</summary>
public static class PickingTexts
{
    public const string Title = "Toplama Listeleri";

    /// <summary>A line whose suggested shelf no longer covers what is left (K8).</summary>
    public const string SuggestionChanged = "Öneri değişti";

    /// <summary>A line no shelf was found for (K4).</summary>
    public const string ChooseShelf = "Raf seçin";
    public const string ChooseCondition = "Muhafazayı seçin.";

    /// <summary>What a shelf holds could not be read; saving tries again.</summary>
    public const string ShelfNotRead = "Raftaki mal okunamadı; kaydederken yeniden denenir.";

    /// <summary>The place of a line as the screens name it: the shelf's code, "Gelenler", or that one must be chosen.</summary>
    public static string PlaceName(string? binCode) => binCode switch
    {
        null => ChooseShelf,
        BinAreas.IncomingCode => BinNames.KindOf(BinKind.Incoming),
        _ => binCode,
    };

    /// <summary>What a list that has just closed says.</summary>
    public static string ClosedNotice(PickCloseKind? kind) => kind switch
    {
        PickCloseKind.Completed => "Liste tamamlandı; mal Gidecekler'de teslim bekliyor.",
        PickCloseKind.SourceDone => "Liste kapandı: siparişin alacağı mal kalmadı.",
        _ => "Liste kapatıldı.",
    };
}

/// <summary>
/// The pick list API of T2-04 (Toplama listesi) as the screens use it. Every call returns a result instead of throwing; a
/// write answers with the list as it now stands.
/// </summary>
public interface IPickingClient
{
    Task<ApiResult<PickListDetail>> OpenAsync(OpenPickListRequest request);

    Task<ApiResult<PickListPage>> ListAsync(PickListQuery query, CancellationToken cancellationToken = default);

    Task<ApiResult<PickListLinePage>> ListLinesAsync(PickListQuery query, CancellationToken cancellationToken = default);

    Task<ApiResult<PickListDetail>> GetAsync(Guid id);

    Task<ApiResult<PickResult>> PickAsync(Guid id, PickRequest request);

    Task<ApiResult<PickListDetail>> CloseAsync(Guid id, ClosePickListRequest request);
}
