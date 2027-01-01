using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Net.Http.Headers;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Quotes.Pdf;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Crm.Quotes;

/// <summary>The PDF of a revision and Teklif Ayarları (CRM-06).</summary>
internal static class QuotePdfEndpoints
{
    private const string PdfType = "application/pdf";

    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/quotes/{id:guid}/revisions/{no:int}/pdf", PdfAsync).RequireAuthorization(PermissionPolicy.For(CrmPermissions.QuotesView));

        var settings = api.MapGroup("/quotes/settings").RequireAuthorization(PermissionPolicy.For(CrmPermissions.QuoteSettingsManage));
        settings.MapGet("/", async (QuoteSettingsStore store, CancellationToken cancellationToken) => Results.Ok(await store.ReadAsync(cancellationToken)));
        settings.MapPut("/", async (SaveQuoteSettingsRequest request, QuoteSettingsStore store, CancellationToken cancellationToken) =>
            await store.SaveAsync(request, cancellationToken) switch
            {
                { Problem: { } problem } => ApiProblems.Validation(problem),
                { Stale: true } => ApiProblems.Conflict(QuoteSettingsStore.StaleMessage),
                var saved => Results.Ok(saved.Settings),
            });
        settings.MapPost("/sample", SampleAsync);
    }

    /// <summary>The PDF carries the customer's address, so it takes the right to see the details of a party as well (S75).</summary>
    private static async Task<IResult> PdfAsync(Guid id, int no, HttpContext http, CrmAccess access, QuotePdfs pdfs, CancellationToken cancellationToken)
    {
        if (!await access.SeesPartyDetailsAsync())
        {
            return ApiProblems.Forbidden(new(string.Empty, "Teklifin PDF'inde müşterinin adresi yazar; açmak için cari detaylarını görme yetkisi gerekir."));
        }

        return await pdfs.FindAsync(id, no, cancellationToken) switch
        {
            { Problem: { } problem } => ApiProblems.Conflict(problem),
            { Content: { } content, FileName: { } name } => File(http, content, name),
            _ => Results.NotFound(),
        };
    }

    private static async Task<IResult> SampleAsync(
        SaveQuoteSettingsRequest request, HttpContext http, QuotePdfs pdfs, IUserDirectory users, ICurrentUser user, CancellationToken cancellationToken)
    {
        var (clean, problem) = QuoteSettingsRules.Check(request);
        if (clean is null)
        {
            return ApiProblems.Validation(problem!);
        }

        var name = user.UserId is { } id ? (await users.FindManyAsync([id], cancellationToken)).GetValueOrDefault(id)?.FullName : null;
        return await pdfs.TrySampleAsync(clean, name, cancellationToken) is { } content ? File(http, content, "ornek-teklif.pdf") : ApiProblems.Conflict(QuotePdfs.NotMadeMessage);
    }

    /// <summary>As a download that nothing between the server and the user keeps, and that may run and load nothing.</summary>
    private static IResult File(HttpContext http, byte[] content, string name)
    {
        var headers = http.Response.Headers;
        headers.CacheControl = "private, no-store";
        headers.XContentTypeOptions = "nosniff";
        headers.ContentSecurityPolicy = "default-src 'none'; sandbox; frame-ancestors 'none'";
        headers[HeaderNames.Vary] = HeaderNames.Cookie;
        return Results.File(content, PdfType, name);
    }
}
