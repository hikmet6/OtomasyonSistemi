using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Organization;

/// <summary>The general rates (Genel Kur) of the Organization API as the screens use them. Every call returns a result instead of throwing.</summary>
public interface IGeneralRatesClient
{
    /// <summary>The newest rate of each currency that has one; for whoever is signed in.</summary>
    Task<ApiResult<IReadOnlyList<GeneralRateInfo>>> GetNewestAsync();

    Task<ApiResult<GeneralRateInfo>> EnterAsync(EnterGeneralRateRequest request);

    Task<ApiResult<GeneralRateHistory>> GetHistoryAsync(int skip, int take);
}
