using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;

namespace Otomasyon.Modules.Catalog.Search;

/// <summary>
/// Endpoint filters that tell the change feed after a write that succeeded (issue 08): the endpoint has saved (and
/// committed) by the time it returns, so the feed runs after the transaction, as the feed requires.
/// </summary>
internal static class CatalogChangeFilters
{
    /// <summary>Categories, brands, units and belt profiles: names, the tree, the size roles and the profile table.</summary>
    public static TBuilder PublishesReferenceData<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            if (Succeeded(result))
            {
                await context.HttpContext.RequestServices.GetRequiredService<ICatalogChangeFeed>().ReferenceDataChangedAsync();
            }

            return result;
        });

    /// <summary>A base code saved on its own screen: its sizes or belt values.</summary>
    public static TBuilder PublishesBaseCode<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            if (Succeeded(result) && result is IValueHttpResult { Value: BaseCodeSummary saved })
            {
                await context.HttpContext.RequestServices.GetRequiredService<ICatalogChangeFeed>().BaseCodeSavedAsync(saved.Id);
            }

            return result;
        });

    private static bool Succeeded(object? result) => result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 };
}
