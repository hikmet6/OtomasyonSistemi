using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.Modules.Crm.Discounts;

/// <summary>"İskontolar" of the company card, and what the cards of a quote start with (CRM-11).</summary>
internal static class DiscountEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var discounts = api.MapGroup("/crm/parties/{id:guid}/discounts").RequireAuthorization(PermissionPolicy.For(CrmPermissions.DiscountsManage));
        discounts.MapGet("/", ReadAsync);
        discounts.MapPut("/", SaveAsync); // No live signal: it would tell everybody who sees the card that the discounts changed. Editing reads afresh.

        // Beside the group of the quotes: it changes nothing, so it sends no live signal. A POST because 200 ids are too long for an address.
        api.MapPost("/quotes/discounts", ResolveAsync).RequireAuthorization(PermissionPolicy.For(CrmPermissions.QuotesManage));
    }

    private static async Task<IResult> ReadAsync(Guid id, IPartyDirectory parties, CustomerDiscountStore store, CancellationToken cancellationToken) =>
        await parties.FindAsync(id, cancellationToken) is null ? Results.NotFound() : Results.Ok(await store.ReadAsync(id, cancellationToken));

    private static async Task<IResult> SaveAsync(
        Guid id, SaveCustomerDiscountsRequest request, IPartyDirectory parties, CustomerDiscountStore store, CancellationToken cancellationToken)
    {
        if (await parties.FindAsync(id, cancellationToken) is not { } party)
        {
            return Results.NotFound();
        }

        if (!party.IsCustomer && !party.IsCandidate)
        {
            return ApiProblems.Validation(new("partyId", "İskonto yalnız müşteriye ya da aday müşteriye yazılır."));
        }

        return await store.SaveAsync(id, request, cancellationToken) switch
        {
            { Problem: { } problem } => ApiProblems.Validation(problem),
            { Stale: true } => ApiProblems.Conflict(CustomerDiscountStore.StaleMessage),
            var saved => Results.Ok(saved.Discounts),
        };
    }

    /// <summary>The writer of a quote learns the percents of the cards asked for, not the rules of the customer.</summary>
    private static async Task<IResult> ResolveAsync(QuoteDiscountsRequest request, CustomerDiscountStore store, CancellationToken cancellationToken) =>
        request.ProductIds is { Count: > QuoteLimits.Lines }
            ? ApiProblems.Validation(new("productIds", $"En çok {QuoteLimits.Lines} kart sorulabilir."))
            : Results.Ok(await store.ResolveAsync(request.PartyId, request.ProductIds ?? [], cancellationToken));
}
