using System.Globalization;
using System.Net.Mail;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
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

    /// <summary>How many suggestions a search returns, and how many cards the plain list returns.</summary>
    public const int SuggestionCount = 20;
    public const int ListCount = 500;

    public static string CodeFor(int number) => string.Create(CultureInfo.InvariantCulture, $"C-{number:D6}");
}

internal static class PartyEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var parties = api.MapGroup("/parties");
        parties.MapGet("/", SearchAsync).RequireAuthorization(PermissionPolicy.For(PartiesPermissions.PartiesView));
        parties.MapGet("/{id:guid}", GetAsync).RequireAuthorization(PermissionPolicy.For(PartiesPermissions.PartiesView));

        var manage = parties.MapGroup("").RequireAuthorization(PermissionPolicy.For(PartiesPermissions.PartiesManage));
        manage.MapPost("/", CreateAsync);
        manage.MapPut("/{id:guid}", UpdateAsync);
    }

    /// <summary>
    /// Type-ahead search over title and code, and for holders of the details permission also over tax number
    /// and phone; needs <see cref="PartySearch.MinLength"/> characters. Without <c>q</c> it lists the cards by
    /// code. Rows are <see cref="PartyListItem"/>s; their tax number and phone are null without the details permission.
    /// <c>role</c> (<see cref="PartyRoles"/>) keeps customers or suppliers only, in SQL before the suggestion cap, so a
    /// stock form's customer picker is never filled with suppliers (issue 11).
    /// </summary>
    private static async Task<IResult> SearchAsync(
        string? q, string? role, ClaimsPrincipal user, IAuthorizationService authorization, PartiesDbContext db, CancellationToken cancellationToken)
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
            default:
                return ApiProblems.Validation("role", $"Rol {PartyRoles.Customer} ya da {PartyRoles.Supplier} olmalı.");
        }

        var showDetails = await CanSeeDetailsAsync(user, authorization);
        if (q is null)
        {
            return Results.Ok(await ListItems(parties.OrderBy(p => p.Code).Take(PartyRules.ListCount), showDetails, cancellationToken));
        }

        var text = q.Trim();
        if (text.Length < PartySearch.MinLength)
        {
            return ApiProblems.Validation("q", $"Aramak için en az {PartySearch.MinLength} karakter yazın.");
        }

        // Titles are matched by their folded key, so "istanbul" finds "İSTANBUL RULMAN" whatever the collation.
        var folded = SearchText.Fold(text);
        if (folded.Length == 0)
        {
            // Only marks or invisible characters: nothing to look for, rather than every card.
            return Results.Ok(Array.Empty<PartyListItem>());
        }

        var matches = parties
            .Where(p => p.TitleSearchKey.Contains(folded)
                || p.Code.Contains(text)
                || (showDetails && p.TaxNumber != null && p.TaxNumber.Contains(text))
                || (showDetails && p.Phone != null && p.Phone.Contains(text)))
            .OrderBy(p => p.Title).ThenBy(p => p.Code)
            .Take(PartyRules.SuggestionCount);
        return Results.Ok(await ListItems(matches, showDetails, cancellationToken));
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

    /// <summary>
    /// Whether the caller may see a party's personal data (KVKK): the details permission, or the manage
    /// permission since a manager edits those fields. Checked per request, so the device's channel counts.
    /// </summary>
    private static async Task<bool> CanSeeDetailsAsync(ClaimsPrincipal user, IAuthorizationService authorization) =>
        (await authorization.AuthorizeAsync(user, PermissionPolicy.For(PartiesPermissions.PartiesDetails))).Succeeded
        || (await authorization.AuthorizeAsync(user, PermissionPolicy.For(PartiesPermissions.PartiesManage))).Succeeded;

    private static async Task<IResult> CreateAsync(
        SavePartyRequest request, PartiesDbContext db, ICompanyDirectory company, CancellationToken cancellationToken)
    {
        var party = new Party { Id = Guid.CreateVersion7() };
        if (Apply(request, party) is { } problem)
        {
            return problem;
        }

        party.CompanyId = await company.GetCompanyIdAsync(cancellationToken);
        party.Code = await db.NextCodeAsync(cancellationToken);
        db.Parties.Add(party);
        await db.SaveChangesAsync(cancellationToken);
        return Results.Created($"/api/parties/{party.Id}", ToSummary(party));
    }

    private static async Task<IResult> UpdateAsync(Guid id, SavePartyRequest request, PartiesDbContext db, CancellationToken cancellationToken)
    {
        var party = await db.Parties.SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (party is null)
        {
            return Results.NotFound();
        }

        if (Apply(request, party) is { } problem)
        {
            return problem;
        }

        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(ToSummary(party));
    }

    /// <summary>Checks the request and, when it is fine, copies it onto the card; otherwise returns the 400.</summary>
    private static IResult? Apply(SavePartyRequest request, Party party)
    {
        var title = request.Title?.Trim() ?? string.Empty;
        if (title.Length == 0 || title.Length > PartyRules.TitleLength)
        {
            return ApiProblems.Validation("title", $"Unvan gerekli ve en fazla {PartyRules.TitleLength} karakter olabilir.");
        }

        if (SearchText.Fold(title).Length == 0)
        {
            return ApiProblems.Validation("title", "Unvan yalnızca işaretlerden oluşamaz.");
        }

        if (!Enum.IsDefined(request.Kind))
        {
            return ApiProblems.Validation("kind", "Tür Firma ya da Şahıs olmalı.");
        }

        var taxNumber = Clean(request.TaxNumber);
        if (TaxNumberProblem(request.Kind, taxNumber) is { } taxProblem)
        {
            return ApiProblems.Validation("taxNumber", taxProblem);
        }

        var email = Clean(request.Email);
        if (email is not null && (email.Length > PartyRules.EmailLength || !IsEmail(email)))
        {
            return ApiProblems.Validation("email", "Geçerli bir e-posta adresi girin.");
        }

        var taxOffice = Clean(request.TaxOffice);
        if (taxOffice?.Length > PartyRules.TaxOfficeLength)
        {
            return ApiProblems.Validation("taxOffice", $"Vergi dairesi en fazla {PartyRules.TaxOfficeLength} karakter olabilir.");
        }

        var phone = Clean(request.Phone);
        if (phone?.Length > PartyRules.PhoneLength)
        {
            return ApiProblems.Validation("phone", $"Telefon en fazla {PartyRules.PhoneLength} karakter olabilir.");
        }

        var address = Clean(request.Address);
        if (address?.Length > PartyRules.AddressLength)
        {
            return ApiProblems.Validation("address", $"Adres en fazla {PartyRules.AddressLength} karakter olabilir.");
        }

        party.Title = title;
        party.Kind = request.Kind;
        party.TaxNumber = taxNumber;
        party.TaxOffice = taxOffice;
        party.Phone = phone;
        party.Email = email;
        party.Address = address;
        party.IsCustomer = request.IsCustomer;
        party.IsSupplier = request.IsSupplier;
        party.IsActive = request.IsActive;
        return null;
    }

    /// <summary>
    /// A company (Firma) has a 10-digit VKN. An individual (Şahıs) has an 11-digit TCKN, or a 10-digit VKN
    /// when working as a sole proprietor. Both are checked by their official check digits.
    /// </summary>
    private static string? TaxNumberProblem(PartyKind kind, string? number)
    {
        if (number is null)
        {
            return null;
        }

        var wellShaped = number.All(c => c is >= '0' and <= '9')
            && (number.Length == TaxNumber.VknLength || (kind == PartyKind.Individual && number.Length == TaxNumber.TcknLength));
        if (!wellShaped)
        {
            return "Vergi numarası yalnızca rakamlardan oluşmalı (VKN 10, TCKN 11 hane)"
                + (kind == PartyKind.Company ? "; firma için VKN girin." : ".");
        }

        if (number.Length == TaxNumber.VknLength)
        {
            return TaxNumber.IsValidVkn(number) ? null : "VKN geçerli değil: kontrol hanesi tutmuyor.";
        }

        return TaxNumber.IsValidTckn(number) ? null : "TCKN geçerli değil: kontrol haneleri tutmuyor.";
    }

    private static bool IsEmail(string text) => MailAddress.TryCreate(text, out var address) && address.Address == text;

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static Task<List<PartyListItem>> ListItems(IQueryable<Party> query, bool showDetails, CancellationToken cancellationToken) =>
        query.Select(p => new PartyListItem(
                p.Id, p.Code, p.Title, p.Kind, p.IsCustomer, p.IsSupplier, p.IsActive,
                showDetails ? p.TaxNumber : null, showDetails ? p.Phone : null))
            .ToListAsync(cancellationToken);

    internal static PartySummary ToSummary(Party p) =>
        new(p.Id, p.Code, p.Title, p.Kind, p.TaxNumber, p.TaxOffice, p.Phone, p.Email, p.Address,
            p.IsCustomer, p.IsSupplier, p.IsActive, p.CreatedAt, p.UpdatedAt);
}
