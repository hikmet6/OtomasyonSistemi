using System.Globalization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Otomasyon.Web.Client;
using Otomasyon.Web.Ui;
using Otomasyon.Web.Ui.Auth;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Crm;
using Otomasyon.Web.Ui.Equivalence;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Jobs;
using Otomasyon.Web.Ui.Organization;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Reports;
using Otomasyon.Web.Ui.Search;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped(sp => new HttpClient(new SessionExpiryHandler(sp) { InnerHandler = new HttpClientHandler() })
{
    BaseAddress = new Uri(builder.HostEnvironment.BaseAddress),
});

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo("tr-TR");
CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentCulture;

builder.Services.AddAuthorizationCore();
// Before AddOtomasyonUi, which falls back to no live connection (the desktop app until its adapter comes).
builder.Services.AddScoped<Otomasyon.Web.Ui.Live.ILiveTransport, SignalRLiveTransport>();
builder.Services.AddOtomasyonUi();
builder.Services.AddScoped<IIdentityAdminClient, HttpIdentityAdminClient>();
builder.Services.AddScoped<IOrganizationClient, HttpOrganizationClient>();
builder.Services.AddScoped<IGeneralRatesClient, HttpGeneralRatesClient>();
builder.Services.AddScoped<ICompanyClient, HttpCompanyClient>();
builder.Services.AddScoped<IPartiesClient, HttpPartiesClient>();
builder.Services.AddScoped<ICrmClient, HttpCrmClient>();
builder.Services.AddScoped<ICatalogClient, HttpCatalogClient>();
builder.Services.AddScoped<IEquivalenceClient, HttpEquivalenceClient>();
builder.Services.AddScoped<IInventoryClient, HttpInventoryClient>();
builder.Services.AddScoped<IStockClient, HttpStockClient>();
builder.Services.AddScoped<IStockOperationsClient, HttpStockOperationsClient>();
builder.Services.AddScoped<IOrdersClient, HttpOrdersClient>();
builder.Services.AddScoped<IReceiptsClient, HttpReceiptsClient>();
builder.Services.AddScoped<ICountsClient, HttpCountsClient>();
builder.Services.AddScoped<ICountRoundsClient, HttpCountRoundsClient>();
builder.Services.AddScoped<IPutawayClient, HttpPutawayClient>();
builder.Services.AddScoped<IPutBackClient, HttpPutBackClient>();
builder.Services.AddScoped<IPickingClient, HttpPickingClient>();
builder.Services.AddScoped<ITransfersClient, HttpTransfersClient>();
builder.Services.AddScoped<IReplenishmentClient, HttpReplenishmentClient>();
builder.Services.AddScoped<IDeliveryNotesClient, HttpDeliveryNotesClient>();
builder.Services.AddScoped<IDistributionListsClient, HttpDistributionListsClient>();
builder.Services.AddScoped<ISearchClient, HttpSearchClient>();
builder.Services.AddScoped<IReportsClient, HttpReportsClient>();
builder.Services.AddScoped<Otomasyon.Web.Ui.Notifications.INotificationsClient, HttpNotificationsClient>();
builder.Services.AddScoped<IJobsClient, HttpJobsClient>();
builder.Services.AddScoped<Otomasyon.Web.Ui.Favorites.IFavoritesClient, HttpFavoritesClient>();
// Excel uploads and exports get their own client: a 50,000-card write can outlast the default 100 s timeout.
builder.Services.AddScoped<Otomasyon.Web.Ui.Excel.IExcelClient>(sp => new HttpExcelClient(
    new HttpClient(new SessionExpiryHandler(sp) { InnerHandler = new HttpClientHandler() })
    {
        BaseAddress = new Uri(builder.HostEnvironment.BaseAddress),
        Timeout = HttpExcelClient.Timeout,
    }));
builder.Services.AddScoped<Otomasyon.Web.Ui.Excel.IFileDownloader, JsFileDownloader>();
builder.Services.AddScoped<Otomasyon.Web.Ui.Scanning.IBarcodeScanner, JsBarcodeScanner>();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<CookieAuthenticationStateProvider>();
builder.Services.AddScoped<AuthenticationStateProvider>(sp => sp.GetRequiredService<CookieAuthenticationStateProvider>());
builder.Services.AddScoped<IAuthClient>(sp => sp.GetRequiredService<CookieAuthenticationStateProvider>());

await builder.Build().RunAsync();
