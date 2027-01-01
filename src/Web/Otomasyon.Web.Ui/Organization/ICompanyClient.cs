using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Organization;

/// <summary>The company's own data (Firma Bilgileri) of the Organization API as the screens use it. Every call returns a result instead of throwing.</summary>
public interface ICompanyClient
{
    /// <summary>For whoever is signed in.</summary>
    Task<ApiResult<CompanyDetails>> GetAsync();

    Task<ApiResult<CompanyDetails>> SaveAsync(SaveCompanyRequest request);

    Task<ApiResult<CompanyLogoInfo>> SaveLogoAsync(SaveCompanyLogoRequest request);

    /// <summary>Removes the logo the user saw; another one is left as it is and the call refused.</summary>
    Task<ApiResult> RemoveLogoAsync(CompanyLogoInfo seen);

    /// <summary>Where a page shows the picture from.</summary>
    string LogoAddress(CompanyLogoInfo logo);
}
