using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Infrastructure.Auditing;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Discounts;
using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.Modules.Crm.Quotes;
using Otomasyon.Modules.Crm.Quotes.Pdf;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.Modules.Crm;

public static class CrmModule
{
    public static IServiceCollection AddCrmModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Otomasyon")
            ?? throw new InvalidOperationException("ConnectionStrings:Otomasyon is not configured.");

        services.AddDbContext<CrmDbContext>((provider, options) => options
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", CrmDbContext.Schema))
            .AddInterceptors(provider.GetRequiredService<AuditingInterceptor>()));
        services.AddScoped<CrmAccess>();
        services.AddScoped<SnapshotReads<CrmDbContext>>();
        services.AddScoped<QuoteReader>();
        services.AddScoped<QuoteWriter>();
        services.AddScoped<QuoteActions>();
        services.AddScoped<QuoteOrdering>();
        services.AddScoped<QuoteSettingsStore>();
        services.AddScoped<QuotePdfs>();
        services.AddScoped<CustomerDiscountStore>();
        services.AddSingleton<IQuotePdf, QuotePdf>();
        services.AddQuoteList();

        string[] sales = [StartingRoles.BranchManager, StartingRoles.Sales];
        services.AddSingleton(new PermissionDefinition(
            CrmPermissions.ContactsView, "CRM", "İlgili Kişiler", "Görüntüle",
            "Carinin ilgili kişilerini ad ve görevleriyle görür", sales));
        services.AddSingleton(new PermissionDefinition(
            CrmPermissions.ContactsDetails, "CRM", "İlgili Kişiler", "Kişi detaylarını görme",
            "İlgili kişinin telefon, e-posta ve notunu görür (KVKK)", sales));
        services.AddSingleton(new PermissionDefinition(
            CrmPermissions.ContactsManage, "CRM", "İlgili Kişiler", "Yönet",
            "İlgili kişi ekler, düzenler ve pasife alır; detaylarını da görür", sales));
        services.AddSingleton(new PermissionDefinition(
            CrmPermissions.ActivitiesView, "CRM", "Aktiviteler", "Görüntüle",
            "Cariyle yapılan görüşme, ziyaret ve notları görür", sales));
        services.AddSingleton(new PermissionDefinition(
            CrmPermissions.ActivitiesManage, "CRM", "Aktiviteler", "Yönet",
            "Aktivite ekler; herkesin aktivitesini düzenler ve siler", sales));
        services.AddSingleton(new PermissionDefinition(
            CrmPermissions.QuotesView, "CRM", "Teklifler", "Görüntüle",
            "Teklifleri fiyatlarıyla görür", sales));
        services.AddSingleton(new PermissionDefinition(
            CrmPermissions.QuotesManage, "CRM", "Teklifler", "Yönet",
            "Teklif yazar, gönderir, revize eder, kapatır; teklifleri de görür. Siparişe çevirmek için sipariş oluşturma ve fiyat görme de gerekir. Teklif yazmak için ürün ve cari görme yetkileri de gerekir.", sales));
        services.AddSingleton(new PermissionDefinition(
            CrmPermissions.DiscountsManage, "CRM", "Müşteri İskontoları", "Yönet",
            "Müşterinin genel iskontosunu, marka ve kategori istisnalarını görür ve değiştirir; teklif yazmak için gerekmez", [StartingRoles.BranchManager]));
        services.AddSingleton(new PermissionDefinition(
            CrmPermissions.QuoteSettingsManage, "CRM", "Teklif Ayarları", "Yönet",
            "Yeni tekliflerin varsayılanlarını, PDF'e basılan genel koşulları ve banka bilgilerini değiştirir", [StartingRoles.BranchManager]));

        return services;
    }

    /// <summary>Maps the module's endpoints under the host's <c>/api</c> group.</summary>
    public static IEndpointRouteBuilder MapCrmEndpoints(this IEndpointRouteBuilder api)
    {
        ContactEndpoints.Map(api);
        ActivityEndpoints.Map(api);
        QuoteEndpoints.Map(api);
        QuotePdfEndpoints.Map(api);
        DiscountEndpoints.Map(api);
        QuoteListEndpoints.Map(api);
        return api;
    }

    /// <summary>Applies the module's migrations and writes the quote settings a new installation starts with; Organization comes first.</summary>
    public static async Task InitializeCrmModuleAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CrmDbContext>().Database.MigrateAsync(cancellationToken);
        await scope.ServiceProvider.GetRequiredService<QuoteSettingsStore>().EnsureAsync(cancellationToken);
    }
}
