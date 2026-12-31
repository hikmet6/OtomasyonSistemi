using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Crm.Quotes;

internal static class QuoteEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var quotes = api.MapGroup("/quotes");
        var view = quotes.MapGroup("").RequireAuthorization(PermissionPolicy.For(CrmPermissions.QuotesView));
        view.MapGet("/{id:guid}", async (Guid id, QuoteReader reader, CancellationToken cancellationToken) =>
            await reader.FindAsync(id, cancellationToken) is { } quote ? Results.Ok(quote) : Results.NotFound());
        view.MapGet("/{id:guid}/revisions/{no:int}", async (Guid id, int no, QuoteReader reader, CancellationToken cancellationToken) =>
            await reader.FindRevisionAsync(id, no, cancellationToken) is { } revision ? Results.Ok(revision) : Results.NotFound());

        var manage = quotes.MapGroup("").RequireAuthorization(PermissionPolicy.For(CrmPermissions.QuotesManage)).PublishesLive(LiveTopic.Quotes);
        manage.MapGet("/defaults", async (QuoteSettingsStore settings, CancellationToken cancellationToken) =>
            Results.Ok(await settings.DefaultsAsync(cancellationToken)));
        manage.MapPost("/", async (SaveQuoteRequest request, QuoteWriter writer, QuoteReader reader, CancellationToken cancellationToken) =>
            await AnswerAsync(await writer.CreateAsync(request, cancellationToken), reader));
        manage.MapPut("/{id:guid}/draft", async (Guid id, SaveQuoteRequest request, QuoteWriter writer, QuoteReader reader, CancellationToken cancellationToken) =>
            await AnswerAsync(await writer.SaveDraftAsync(id, request, cancellationToken), reader));
        manage.MapDelete("/{id:guid}/draft", async (Guid id, [FromBody] QuoteActionRequest request, QuoteActions actions, QuoteReader reader, CancellationToken cancellationToken) =>
            await AnswerAsync(await actions.DiscardDraftAsync(id, request, cancellationToken), reader));
        manage.MapPost("/{id:guid}/send", async (Guid id, QuoteActionRequest request, QuoteActions actions, QuoteReader reader, CancellationToken cancellationToken) =>
            await AnswerAsync(await actions.SendAsync(id, request, cancellationToken), reader));
        manage.MapPost("/{id:guid}/revisions", async (Guid id, QuoteActionRequest request, QuoteActions actions, QuoteReader reader, CancellationToken cancellationToken) =>
            await AnswerAsync(await actions.ReviseAsync(id, request, cancellationToken), reader));
        manage.MapPost("/{id:guid}/close", async (Guid id, CloseQuoteRequest request, QuoteActions actions, QuoteReader reader, CancellationToken cancellationToken) =>
            await AnswerAsync(await actions.CloseAsync(id, request, cancellationToken), reader));
        manage.MapPost("/{id:guid}/reopen", async (Guid id, QuoteActionRequest request, QuoteActions actions, QuoteReader reader, CancellationToken cancellationToken) =>
            await AnswerAsync(await actions.ReopenAsync(id, request, cancellationToken), reader));
    }

    /// <summary>The quote as it stands. Once written, a caller who hangs up stops nothing: the live signal of the answer goes out.</summary>
    private static async Task<IResult> AnswerAsync(QuoteOutcome outcome, QuoteReader reader) => outcome switch
    {
        { Status: 404 } => Results.NotFound(),
        { Status: 409, Problem: { } problem } => problem.Field.Length == 0 ? ApiProblems.Conflict(problem.Message) : ApiProblems.Conflict(problem),
        { Problem: { } problem } => ApiProblems.Validation(problem),
        { Status: 201 } => Results.Created($"/api/quotes/{outcome.Id}", await reader.FindAsync(outcome.Id, CancellationToken.None)),
        _ => Results.Ok(await reader.FindAsync(outcome.Id, CancellationToken.None)),
    };
}
