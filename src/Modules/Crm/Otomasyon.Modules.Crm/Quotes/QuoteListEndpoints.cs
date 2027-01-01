using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.Modules.Crm.Quotes;

/// <summary>Teklifler: the list, its Excel file and the counts of a company card, read only.</summary>
internal static class QuoteListEndpoints
{
    public static IServiceCollection AddQuoteList(this IServiceCollection services)
    {
        services.AddScoped<QuoteListReader>();
        services.AddScoped<IExportSource, QuoteExportSource>();
        services.AddSingleton(new PermissionDefinition(
            CrmPermissions.QuotesExport, "CRM", "Teklifler", "Excel'e aktar",
            "Teklif listesini tutarlarıyla Excel dosyası olarak indirir", [StartingRoles.BranchManager]));
        return services;
    }

    public static void Map(IEndpointRouteBuilder api)
    {
        var quotes = api.MapGroup("/quotes").RequireAuthorization(PermissionPolicy.For(CrmPermissions.QuotesView));
        quotes.MapGet("/", async (
            string? q, string? state, Guid? partyId, Guid? preparedBy, DateOnly? from, DateOnly? to, int? skip, int? take, QuoteListReader reader, CancellationToken cancellationToken) =>
        {
            // A name nobody knows becomes a state nobody defined, which the filter refuses.
            var shown = string.IsNullOrWhiteSpace(state) ? QuoteListState.All : Enum.TryParse<QuoteListState>(state, ignoreCase: true, out var named) ? named : (QuoteListState)(-1);
            var filter = new QuoteListFilter(q, shown, partyId, preparedBy, from, to);
            var (first, count) = (skip ?? 0, take ?? QuoteListLimits.PageSize);
            return (CrmRules.CheckPage(first, count, QuoteListLimits.MaxPageSize) ?? filter.Check()) is { } problem
                ? ApiProblems.Validation(problem)
                : Results.Ok(await reader.ReadAsync(filter, first, count, cancellationToken));
        });
        quotes.MapGet("/counts", async (Guid partyId, QuoteListReader reader, CancellationToken cancellationToken) =>
            Results.Ok(await reader.CountAsync(partyId, cancellationToken)));
        quotes.MapGet("/preparers", async (QuoteListReader reader, CancellationToken cancellationToken) =>
            Results.Ok(await reader.PreparersAsync(cancellationToken)));
    }
}
