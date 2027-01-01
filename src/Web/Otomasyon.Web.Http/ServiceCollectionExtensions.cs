using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Crm;
using Otomasyon.Web.Ui.Equivalence;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Favorites;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Jobs;
using Otomasyon.Web.Ui.Notifications;
using Otomasyon.Web.Ui.Organization;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Reports;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Web.Http;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the API clients of the shared screens and the <see cref="HttpClient"/> they use. <paramref name="createHttpClient"/>
    /// makes one with the API's address and the host's handlers (<see cref="SessionExpiryHandler"/> among them); it is called once for
    /// the shared client and once for the Excel client, so it must give a new one each time.
    /// </summary>
    public static IServiceCollection AddOtomasyonApiClients(this IServiceCollection services, Func<IServiceProvider, HttpClient> createHttpClient)
    {
        services.AddScoped(createHttpClient);
        services.AddScoped<IIdentityAdminClient, HttpIdentityAdminClient>();
        services.AddScoped<IOrganizationClient, HttpOrganizationClient>();
        services.AddScoped<IGeneralRatesClient, HttpGeneralRatesClient>();
        services.AddScoped<ICompanyClient, HttpCompanyClient>();
        services.AddScoped<IPartiesClient, HttpPartiesClient>();
        services.AddScoped<ICrmClient, HttpCrmClient>();
        services.AddScoped<ICatalogClient, HttpCatalogClient>();
        services.AddScoped<IEquivalenceClient, HttpEquivalenceClient>();
        services.AddScoped<IInventoryClient, HttpInventoryClient>();
        services.AddScoped<IStockClient, HttpStockClient>();
        services.AddScoped<IStockOperationsClient, HttpStockOperationsClient>();
        services.AddScoped<IOrdersClient, HttpOrdersClient>();
        services.AddScoped<IReceiptsClient, HttpReceiptsClient>();
        services.AddScoped<ICountsClient, HttpCountsClient>();
        services.AddScoped<ICountRoundsClient, HttpCountRoundsClient>();
        services.AddScoped<IPutawayClient, HttpPutawayClient>();
        services.AddScoped<IPutBackClient, HttpPutBackClient>();
        services.AddScoped<IPickingClient, HttpPickingClient>();
        services.AddScoped<ITransfersClient, HttpTransfersClient>();
        services.AddScoped<IReplenishmentClient, HttpReplenishmentClient>();
        services.AddScoped<IDeliveryNotesClient, HttpDeliveryNotesClient>();
        services.AddScoped<IDistributionListsClient, HttpDistributionListsClient>();
        services.AddScoped<ISearchClient, HttpSearchClient>();
        services.AddScoped<IReportsClient, HttpReportsClient>();
        services.AddScoped<INotificationsClient, HttpNotificationsClient>();
        services.AddScoped<IJobsClient, HttpJobsClient>();
        services.AddScoped<IFavoritesClient, HttpFavoritesClient>();
        // Excel uploads and exports get their own client: a 50,000-card write can outlast the default 100 s timeout.
        services.AddScoped<IExcelClient>(sp =>
        {
            var http = createHttpClient(sp);
            http.Timeout = HttpExcelClient.Timeout;
            return new HttpExcelClient(http);
        });
        return services;
    }
}
