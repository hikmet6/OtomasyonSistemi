using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Organization.Persistence;

namespace Otomasyon.Modules.Organization;

/// <summary>Field limits and rules of a location.</summary>
internal static partial class BranchRules
{
    public const int CodeLength = 20;
    public const int NameLength = 100;
    public const int MaxIpRanges = 50;

    [GeneratedRegex(@"^[A-Z0-9][A-Z0-9-]*$", RegexOptions.CultureInvariant)]
    public static partial Regex CodeFormat();
}

internal static class BranchEndpoints
{
    private const string StaleMessage = "Lokasyon siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";

    public static void Map(IEndpointRouteBuilder api)
    {
        var branches = api.MapGroup("/branches");
        branches.MapGet("/", ListAsync).RequireAuthorization(PermissionPolicy.For(OrganizationPermissions.BranchesView));

        var manage = branches.MapGroup("").RequireAuthorization(PermissionPolicy.For(OrganizationPermissions.BranchesManage));
        manage.MapPost("/", CreateAsync);
        manage.MapPut("/{id:guid}", UpdateAsync);
    }

    private static async Task<IResult> ListAsync(
        IBranchDirectory directory, ClaimsPrincipal user, IAuthorizationService authorization, CancellationToken cancellationToken)
    {
        var branches = await directory.ListAsync(cancellationToken);
        IReadOnlyList<BranchInfo> visible = await CanSeeRangesAsync(user, authorization) ? branches : [.. branches.Select(WithoutRanges)];
        return Results.Ok(visible);
    }

    /// <summary>
    /// Whether the caller may see the locations' IP ranges, which map the work network; without the
    /// manage permission they come back empty. <see cref="IBranchDirectory"/> keeps them for other modules.
    /// </summary>
    private static async Task<bool> CanSeeRangesAsync(ClaimsPrincipal user, IAuthorizationService authorization) =>
        (await authorization.AuthorizeAsync(user, PermissionPolicy.For(OrganizationPermissions.BranchesManage))).Succeeded;

    private static BranchInfo WithoutRanges(BranchInfo branch) => branch with { AllowedIpRanges = [] };

    /// <summary>The saved location as the caller may see it (create and update already need the manage permission).</summary>
    private static async Task<BranchInfo> ForCallerAsync(Branch branch, ClaimsPrincipal user, IAuthorizationService authorization)
    {
        var info = BranchDirectory.ToInfo(branch);
        return await CanSeeRangesAsync(user, authorization) ? info : WithoutRanges(info);
    }

    private static async Task<IResult> CreateAsync(
        CreateBranchRequest request,
        OrganizationDbContext db,
        ICompanyDirectory company,
        ClaimsPrincipal user,
        IAuthorizationService authorization,
        IEnumerable<IBranchCreatedHandler> handlers,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // The invariant culture keeps an i an i; Turkish casing would turn it into İ.
        var code = (request.Code ?? string.Empty).Trim().ToUpperInvariant();
        if (code.Length == 0 || code.Length > BranchRules.CodeLength || !BranchRules.CodeFormat().IsMatch(code))
        {
            return ApiProblems.Validation(
                "code", $"Kod 1-{BranchRules.CodeLength} karakter olmalı; yalnızca harf (A-Z), rakam ve tire içerebilir.");
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        if (await db.Branches.AnyAsync(b => b.CompanyId == companyId && b.Code == code, cancellationToken))
        {
            return ApiProblems.Validation("code", "Bu kodlu bir lokasyon zaten var.");
        }

        var branch = new Branch { Id = Guid.CreateVersion7(), CompanyId = companyId, Code = code };
        if (Validate(request.Name, request.Type, request.AllowedIpRanges, branch) is { } problem)
        {
            return problem;
        }

        branch.HasReservedArea = request.HasReservedArea;
        db.Branches.Add(branch);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Another request created the same code between the check above and the save.
            return ApiProblems.Validation("code", "Bu kodlu bir lokasyon zaten var.");
        }

        await NotifyCreatedAsync(BranchDirectory.ToInfo(branch), handlers, loggers, cancellationToken);
        return Results.Created($"/api/branches/{branch.Id}", await ForCallerAsync(branch, user, authorization));
    }

    /// <summary>
    /// Runs the other modules' hooks for a saved location. The location stays created whatever they do: each module
    /// keeps its own database and repairs what a failed hook left out, so a failure is only logged.
    /// </summary>
    private static async Task NotifyCreatedAsync(
        BranchInfo branch, IEnumerable<IBranchCreatedHandler> handlers, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        foreach (var handler in handlers)
        {
            try
            {
                await handler.HandleAsync(branch, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                loggers.CreateLogger(typeof(BranchEndpoints)).LogError(
                    exception, "Location {BranchCode} was created but the {Handler} hook failed.", branch.Code, handler.GetType().Name);
            }
        }
    }

    private static async Task<IResult> UpdateAsync(
        Guid id,
        UpdateBranchRequest request,
        OrganizationDbContext db,
        ClaimsPrincipal user,
        IAuthorizationService authorization,
        CancellationToken cancellationToken)
    {
        var branch = await db.Branches.SingleOrDefaultAsync(b => b.Id == id, cancellationToken);
        if (branch is null)
        {
            return Results.NotFound();
        }

        if (RowVersions.IsStale(request.RowVersion, branch.RowVersion))
        {
            return ApiProblems.Conflict(StaleMessage);
        }

        if (Validate(request.Name, request.Type, request.AllowedIpRanges, branch) is { } problem)
        {
            return problem;
        }

        branch.HasReservedArea = request.HasReservedArea;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblems.Conflict(StaleMessage);
        }

        return Results.Ok(await ForCallerAsync(branch, user, authorization));
    }

    /// <summary>Checks the shared fields and, when they are fine, copies them onto the location.</summary>
    private static IResult? Validate(string? name, BranchType type, IReadOnlyList<string>? ranges, Branch branch)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 || trimmed.Length > BranchRules.NameLength)
        {
            return ApiProblems.Validation("name", $"Ad gerekli ve en fazla {BranchRules.NameLength} karakter olabilir.");
        }

        if (!Enum.IsDefined(type))
        {
            return ApiProblems.Validation("type", "Lokasyon türü Mağaza ya da Depo olmalı.");
        }

        var canonical = new List<string>();
        foreach (var text in ranges ?? [])
        {
            if (!IpRange.TryParse(text, out var range))
            {
                return ApiProblems.Validation(
                    "allowedIpRanges",
                    $"\"{text}\" geçerli bir IP aralığı değil. Örnek: 192.168.1.0/24 ya da tek adres 203.0.113.7.");
            }

            if (range.IncludesThisComputer)
            {
                return ApiProblems.Validation(
                    "allowedIpRanges",
                    $"\"{text}\" sunucunun kendi adresini de kapsıyor; işyerinin internetteki sabit IP adresini yazın. Örnek: 203.0.113.7.");
            }

            if (!canonical.Contains(range.Format(), StringComparer.Ordinal))
            {
                canonical.Add(range.Format());
            }
        }

        if (canonical.Count > BranchRules.MaxIpRanges)
        {
            return ApiProblems.Validation("allowedIpRanges", $"En fazla {BranchRules.MaxIpRanges} IP aralığı girilebilir.");
        }

        branch.Name = trimmed;
        branch.Type = type;
        branch.AllowedIpRanges = canonical;
        return null;
    }
}
