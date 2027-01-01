using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Parties.Persistence;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Parties;

/// <summary>Field limits and rules of a party card.</summary>
internal static class PartyRules
{
    public const int TitleLength = 200;
    public const int TaxOfficeLength = 100;
    public const int PhoneLength = 30;
    public const int EmailLength = 200;
    public const int AddressLength = 500;
    public const int KeyLength = 64;

    /// <summary>How many suggestions a search returns to a box, and how many cards the list returns, searched or not.</summary>
    public const int SuggestionCount = 20;
    public const int ListCount = PartyLists.Parties;

    public static string CodeFor(int number) => string.Create(CultureInfo.InvariantCulture, $"C-{number:D6}");

    /// <summary>A new card may come without a key; one that is there is as long as the other forms' (CrmRules, FormRules).</summary>
    public static PartyProblem? CheckKey(string? key) =>
        key is null ? null
        : string.IsNullOrWhiteSpace(key) ? new("idempotencyKey", "İşlem anahtarı gerekli.")
        : key.Length > KeyLength ? new("idempotencyKey", $"İşlem anahtarı en çok {KeyLength} karakter olabilir.")
        : null;

    /// <summary>
    /// The id of the card a form makes, from its key, so the primary key refuses the same form a second time. These ids are stored: the
    /// format may never change (ADR 0009).
    /// </summary>
    public static Guid IdOf(Guid companyId, string key) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"party:{companyId:D}:{key}")).AsSpan(0, 16));
}

internal static class PartyEndpoints
{
    private const string PrimaryKey = "PK_Parties";
    private const string StaleMessage = "Cari kartı siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";
    private const string NotCandidateMessage = "Cari artık aday müşteri değil; müşteri yapmak için kartı düzenleyin.";

    public static void Map(IEndpointRouteBuilder api)
    {
        var parties = api.MapGroup("/parties");
        parties.MapGet("/", SearchAsync).RequireAuthorization(PermissionPolicy.For(PartiesPermissions.PartiesView));
        parties.MapGet("/{id:guid}", GetAsync).RequireAuthorization(PermissionPolicy.For(PartiesPermissions.PartiesView));
        parties.MapGet("/retail", GetRetailAsync).RequireAuthorization(PermissionPolicy.For(PartiesPermissions.PartiesView));

        var manage = parties.MapGroup("").RequireAuthorization(PermissionPolicy.For(PartiesPermissions.PartiesManage));
        manage.MapPost("/", CreateAsync);
        manage.MapPut("/{id:guid}", UpdateAsync);
        manage.MapPost("/{id:guid}/make-customer", MakeCustomerAsync);
    }

    /// <summary>
    /// Type-ahead search over title and code, and for holders of the details permission also over tax number
    /// and phone; needs <see cref="PartySearch.MinLength"/> characters. Without <c>q</c> it lists the cards by
    /// code. Rows are <see cref="PartyListItem"/>s; their tax number and phone are null without the details permission.
    /// <c>role</c> (<see cref="PartyRoles"/>) keeps the cards of that role only, in SQL before the suggestion cap, so a
    /// stock form's customer picker is never filled with suppliers (issue 11); <c>active</c>=true likewise leaves out
    /// the passive cards, which a form does not offer. <c>list</c> is the Cariler list asking: its search has the list's cap
    /// and not that of the boxes.
    /// </summary>
    private static async Task<IResult> SearchAsync(
        string? q, string? role, bool? list, bool? active, ClaimsPrincipal user, IAuthorizationService authorization, PartiesDbContext db, CancellationToken cancellationToken)
    {
        var showDetails = await CanSeeDetailsAsync(user, authorization);
        var (query, field, message) = Query(q, role, showDetails, db);
        if (field is not null)
        {
            return ApiProblems.Validation(field, message!);
        }

        if (active == true)
        {
            query = query?.Where(p => p.IsActive);
        }

        return query is null
            ? Results.Ok(Array.Empty<PartyListItem>())
            : Results.Ok(await ListItems(query.Take(q is null || list == true ? PartyRules.ListCount : PartyRules.SuggestionCount), showDetails, cancellationToken));
    }

    /// <summary>
    /// The party list's query, ordered: the whole list by code, or the matches of a search by title (the screen takes the
    /// first page or the suggestions; the Excel export pages through it). Null finds nothing; a field and message refuse.
    /// </summary>
    internal static (IQueryable<Party>? Query, string? Field, string? Message) Query(string? q, string? role, bool showDetails, PartiesDbContext db)
    {
        var parties = db.Parties.AsNoTracking();
        switch (role)
        {
            case null or "":
                break;
            case PartyRoles.Customer:
                parties = parties.Where(p => p.IsCustomer);
                break;
            case PartyRoles.Supplier:
                parties = parties.Where(p => p.IsSupplier);
                break;
            case PartyRoles.Candidate:
                parties = parties.Where(p => p.IsCandidate);
                break;
            case PartyRoles.Quotable:
                parties = parties.Where(p => p.IsCustomer || p.IsCandidate);
                break;
            case PartyRoles.Recorded:
                parties = parties.Where(p => !p.IsCandidate || p.WasSupplier);
                break;
            default:
                return (null, "role", $"Rol {PartyRoles.Customer}, {PartyRoles.Candidate}, {PartyRoles.Quotable}, {PartyRoles.Supplier} ya da {PartyRoles.Recorded} olmalı.");
        }

        if (q is null)
        {
            return (parties.OrderBy(p => p.Code), null, null);
        }

        var text = q.Trim();
        if (text.Length < PartySearch.MinLength)
        {
            return (null, "q", $"Aramak için en az {PartySearch.MinLength} karakter yazın.");
        }

        // Titles are matched by their folded key, so "istanbul" finds "İSTANBUL RULMAN" whatever the collation.
        var folded = SearchText.Fold(text);
        if (folded.Length == 0)
        {
            // Only marks or invisible characters: nothing to look for, rather than every card.
            return (null, null, null);
        }

        return (parties
            .Where(p => p.TitleSearchKey.Contains(folded)
                || p.Code.Contains(text)
                || (showDetails && p.TaxNumber != null && p.TaxNumber.Contains(text))
                || (showDetails && p.Phone != null && p.Phone.Contains(text)))
            .OrderBy(p => p.Title).ThenBy(p => p.Code), null, null);
    }

    /// <summary>The full card; without the details permission its personal fields come back null.</summary>
    private static async Task<IResult> GetAsync(
        Guid id, ClaimsPrincipal user, IAuthorizationService authorization, PartiesDbContext db, CancellationToken cancellationToken)
    {
        var party = await db.Parties.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (party is null)
        {
            return Results.NotFound();
        }

        var card = ToSummary(party);
        return Results.Ok(await CanSeeDetailsAsync(user, authorization)
            ? card
            : card with { TaxNumber = null, TaxOffice = null, Phone = null, Email = null, Address = null });
    }

    /// <summary>"Perakende" for one touch (T2-08); not found once the owner made it passive or took "Müşteri" off it.</summary>
    private static async Task<IResult> GetRetailAsync(ICompanyDirectory company, PartiesDbContext db, CancellationToken cancellationToken)
    {
        var id = RetailParty.IdFor(await company.GetCompanyIdAsync(cancellationToken));
        var found = await ListItems(db.Parties.AsNoTracking().Where(p => p.Id == id && p.IsActive && p.IsCustomer), showDetails: false, cancellationToken);
        return found is [var card] ? Results.Ok(card) : Results.NotFound();
    }

    /// <summary>
    /// Whether the caller may see a party's personal data (KVKK): the details permission, or the manage
    /// permission since a manager edits those fields. Checked per request, so the device's channel counts.
    /// </summary>
    private static async Task<bool> CanSeeDetailsAsync(ClaimsPrincipal user, IAuthorizationService authorization) =>
        (await authorization.AuthorizeAsync(user, PermissionPolicy.For(PartiesPermissions.PartiesDetails))).Succeeded
        || (await authorization.AuthorizeAsync(user, PermissionPolicy.For(PartiesPermissions.PartiesManage))).Succeeded;

    /// <summary>A new card is 201. The same key answers the card it made (200), as it is by now, and takes no code; without a key every request makes one.</summary>
    private static async Task<IResult> CreateAsync(
        SavePartyRequest request, PartyWriter writer, PartiesDbContext db, ICompanyDirectory company, CancellationToken cancellationToken)
    {
        if (PartyRules.CheckKey(request.IdempotencyKey) is { } wrong)
        {
            return ApiProblems.Validation(wrong.Field, wrong.Message);
        }

        Guid? id = request.IdempotencyKey is { } key ? PartyRules.IdOf(await company.GetCompanyIdAsync(cancellationToken), key) : null;
        if (await MadeBeforeAsync(db, id, cancellationToken) is { } before)
        {
            return before;
        }

        try
        {
            var (party, problem) = await writer.CreateAsync(request, save: true, cancellationToken, id);
            return problem is not null
                ? ApiProblems.Validation(problem.Field, problem.Message)
                : Results.Created($"/api/parties/{party!.Id}", ToSummary(party));
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception, PrimaryKey))
        {
            // The same form was sent twice at once and the other one won.
            if (await MadeBeforeAsync(db, id, cancellationToken) is { } winner)
            {
                return winner;
            }

            throw;
        }
    }

    private static async Task<IResult?> MadeBeforeAsync(PartiesDbContext db, Guid? id, CancellationToken cancellationToken) =>
        id is { } made && await db.Parties.AsNoTracking().SingleOrDefaultAsync(p => p.Id == made, cancellationToken) is { } party
            ? Results.Ok(ToSummary(party))
            : null;

    private static async Task<IResult> UpdateAsync(Guid id, SavePartyRequest request, PartiesDbContext db, CancellationToken cancellationToken)
    {
        var party = await db.Parties.SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (party is null)
        {
            return Results.NotFound();
        }

        if (RowVersions.IsStale(request.RowVersion, party.RowVersion))
        {
            return ApiProblems.Conflict(StaleMessage);
        }

        if (PartyWriter.Update(request, party) is { } problem)
        {
            return ApiProblems.Validation(problem.Field, problem.Message);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblems.Conflict(StaleMessage);
        }

        return Results.Ok(ToSummary(party));
    }

    /// <summary>"Müşteriye çevir": a candidate becomes a customer; a repeat answers the same card, and one that is neither is refused.</summary>
    private static async Task<IResult> MakeCustomerAsync(Guid id, IPartyConversion conversion, PartiesDbContext db, CancellationToken cancellationToken)
    {
        return (await conversion.MakeCustomerAsync(id, cancellationToken)).Outcome switch
        {
            PartyConversionOutcome.NotFound => Results.NotFound(),
            PartyConversionOutcome.NotCandidate => ApiProblems.Conflict(NotCandidateMessage),
            _ => Results.Ok(ToSummary(await db.Parties.AsNoTracking().SingleAsync(p => p.Id == id, cancellationToken))),
        };
    }

    private static Task<List<PartyListItem>> ListItems(IQueryable<Party> query, bool showDetails, CancellationToken cancellationToken) =>
        query.Select(p => new PartyListItem(
                p.Id, p.Code, p.Title, p.Kind, p.IsCustomer, p.IsSupplier, p.IsActive,
                showDetails ? p.TaxNumber : null, showDetails ? p.Phone : null, p.IsCandidate))
            .ToListAsync(cancellationToken);

    internal static PartySummary ToSummary(Party p) =>
        new(p.Id, p.Code, p.Title, p.Kind, p.TaxNumber, p.TaxOffice, p.Phone, p.Email, p.Address,
            p.IsCustomer, p.IsSupplier, p.IsActive, p.CreatedAt, p.UpdatedAt, p.RowVersion, p.IsCandidate, p.WasCustomer);
}
