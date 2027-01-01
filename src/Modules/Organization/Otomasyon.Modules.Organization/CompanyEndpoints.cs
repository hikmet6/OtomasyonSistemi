using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Organization.Persistence;

namespace Otomasyon.Modules.Organization;

internal sealed class CompanyProfileReader(OrganizationDbContext db) : ICompanyProfile
{
    public async Task<CompanyProfile> GetAsync(CancellationToken cancellationToken = default)
    {
        var details = await DetailsAsync(db, cancellationToken);
        var logo = await db.CompanyLogos.AsNoTracking()
            .Select(l => new CompanyLogo(l.Content, l.ContentType, l.ContentHash)).SingleOrDefaultAsync(cancellationToken);
        return new(details.Name, details.Address, details.Phone, details.Email, details.Website, details.TaxOffice, details.TaxNumber, logo);
    }

    internal static async Task<CompanyDetails> DetailsAsync(OrganizationDbContext db, CancellationToken cancellationToken)
    {
        var read = await (
            from company in db.Companies.AsNoTracking()
            join profile in db.CompanyProfiles.AsNoTracking() on company.Id equals profile.CompanyId
            join l in db.CompanyLogos.AsNoTracking() on company.Id equals l.CompanyId into logos
            from logo in logos.DefaultIfEmpty()
            select new { company.Name, Profile = profile, Hash = logo == null ? null : logo.ContentHash, Type = logo == null ? null : logo.ContentType })
            .SingleAsync(cancellationToken);
        var p = read.Profile;
        return new(
            read.Name, p.Address, p.Phone, p.Email, p.Website, p.TaxOffice, p.TaxNumber,
            read.Hash is null ? null : new CompanyLogoInfo(read.Hash, read.Type!), p.RowVersion);
    }
}

/// <summary>Firma Bilgileri (ADR 0033): the data and the logo for whoever is signed in, changing them for whoever manages them.</summary>
internal static class CompanyEndpoints
{
    private const string StaleMessage = "Firma bilgileri siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";
    private const string LogoRaceMessage = "Logo bu arada başka biri tarafından değiştirildi; sayfayı yenileyin.";

    /// <summary>Room for 1 MB as base64 and a picture that is somewhat too big, which then gets its own message.</summary>
    private const long LogoRequestLimit = 3 * 1024 * 1024;

    public static void Map(IEndpointRouteBuilder api)
    {
        var company = api.MapGroup("/company").RequireAuthorization();
        company.MapGet("/", async (OrganizationDbContext db, CancellationToken cancellationToken) =>
            Results.Ok(await CompanyProfileReader.DetailsAsync(db, cancellationToken)));
        company.MapGet("/logo/{hash}", LogoAsync)
            .WithMetadata(new ResponseCacheAttribute { Location = ResponseCacheLocation.Client, Duration = (int)TimeSpan.FromDays(365).TotalSeconds });

        var manage = company.MapGroup("").RequireAuthorization(PermissionPolicy.For(OrganizationPermissions.CompanyManage));
        manage.MapPut("/", SaveAsync);
        manage.MapPut("/logo", SaveLogoAsync).WithMetadata(new RequestSizeLimitAttribute(LogoRequestLimit));
        manage.MapDelete("/logo/{hash}", RemoveLogoAsync);
    }

    /// <summary>
    /// The address names the bytes, so a browser keeps them and a new logo has a new address; one that is no more answers 404.
    /// Opened by itself the picture may run nothing.
    /// </summary>
    private static async Task<IResult> LogoAsync(string hash, HttpContext context, OrganizationDbContext db, CancellationToken cancellationToken)
    {
        var logo = await db.CompanyLogos.AsNoTracking().Where(l => l.ContentHash == hash)
            .Select(l => new { l.Content, l.ContentType }).SingleOrDefaultAsync(cancellationToken);
        if (logo is null)
        {
            return Results.NotFound();
        }

        var headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers.ContentSecurityPolicy = "default-src 'none'; sandbox; frame-ancestors 'none'";
        return Results.Bytes(logo.Content, logo.ContentType);
    }

    private static async Task<IResult> SaveAsync(SaveCompanyRequest request, OrganizationDbContext db, CancellationToken cancellationToken)
    {
        var clean = new SaveCompanyRequest(
            Clean(request.Name), Clean(request.Address), Clean(request.Phone), Clean(request.Email), Clean(request.Website), Clean(request.TaxOffice),
            Clean(request.TaxNumber), request.RowVersion);
        if (CompanyRules.Check(clean) is { } wrong)
        {
            return ApiProblems.Validation(wrong.Field, wrong.Message);
        }

        var company = await db.Companies.SingleAsync(cancellationToken);
        var profile = await db.CompanyProfiles.SingleAsync(p => p.CompanyId == company.Id, cancellationToken);
        if (RowVersions.IsStale(clean.RowVersion, profile.RowVersion))
        {
            return ApiProblems.Conflict(StaleMessage);
        }

        company.Name = clean.Name!;
        (profile.Address, profile.Phone, profile.Email) = (clean.Address, clean.Phone, clean.Email);
        (profile.Website, profile.TaxOffice, profile.TaxNumber) = (clean.Website, clean.TaxOffice, clean.TaxNumber);
        // The version is the profile's and stands for the name as well: a save of the name alone moves it too.
        db.Entry(profile).State = EntityState.Modified;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblems.Conflict(StaleMessage);
        }

        return Results.Ok(await CompanyProfileReader.DetailsAsync(db, cancellationToken));
    }

    private static async Task<IResult> SaveLogoAsync(
        SaveCompanyLogoRequest request, OrganizationDbContext db, ICompanyDirectory company, CancellationToken cancellationToken)
    {
        var (type, problem) = CompanyRules.CheckLogo(request.Content);
        if (type is null)
        {
            return ApiProblems.Validation("logo", problem!);
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(request.Content!));
        var logo = await db.CompanyLogos.SingleOrDefaultAsync(cancellationToken);
        if (logo is not null && logo.ContentHash != request.SeenHash && logo.ContentHash != hash)
        {
            return ApiProblems.Conflict(LogoRaceMessage);
        }

        if (logo is null)
        {
            logo = new CompanyLogoRow { CompanyId = await company.GetCompanyIdAsync(cancellationToken) };
            db.CompanyLogos.Add(logo);
        }

        (logo.Content, logo.ContentType, logo.ContentHash) = (request.Content!, type, hash);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException || SqlErrors.IsUniqueViolation(exception))
        {
            return ApiProblems.Conflict(LogoRaceMessage);
        }

        return Results.Ok(new CompanyLogoInfo(logo.ContentHash, logo.ContentType));
    }

    /// <summary>Removes the logo of this hash. None at all is what was asked for; another one stays.</summary>
    private static async Task<IResult> RemoveLogoAsync(string hash, OrganizationDbContext db, CancellationToken cancellationToken) =>
        await db.CompanyLogos.Where(l => l.ContentHash == hash).ExecuteDeleteAsync(cancellationToken) == 0 && await db.CompanyLogos.AnyAsync(cancellationToken)
            ? ApiProblems.Conflict(LogoRaceMessage)
            : Results.NoContent();

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
