using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Organization;

namespace Otomasyon.Web.Client;

/// <summary>The company's data of the Organization API over the browser's HTTP stack.</summary>
internal sealed class HttpCompanyClient(HttpClient http) : ICompanyClient
{
    private const string Url = "api/company";
    private const string LogoUrl = "api/company/logo";

    private readonly ApiHttp api = new(http);

    public Task<ApiResult<CompanyDetails>> GetAsync() => api.GetAsync<CompanyDetails>(Url);

    public Task<ApiResult<CompanyDetails>> SaveAsync(SaveCompanyRequest request) => api.SendAsync<CompanyDetails>(HttpMethod.Put, Url, request);

    public Task<ApiResult<CompanyLogoInfo>> SaveLogoAsync(SaveCompanyLogoRequest request) =>
        api.SendAsync<CompanyLogoInfo>(HttpMethod.Put, LogoUrl, request);

    public Task<ApiResult> RemoveLogoAsync(CompanyLogoInfo seen) => api.DeleteAsync(LogoAddress(seen));

    public string LogoAddress(CompanyLogoInfo logo) => $"{LogoUrl}/{logo.Hash}";
}
