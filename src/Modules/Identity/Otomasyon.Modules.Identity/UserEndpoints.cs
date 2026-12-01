using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.Modules.Identity;

internal static class UserEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var users = api.MapGroup("/users")
            .RequireAuthorization(policy => policy.RequireRole(IdentityModule.AdministratorRole));

        users.MapGet("/", ListAsync);
        users.MapPost("/", CreateAsync);
        users.MapPut("/{id:guid}", UpdateAsync);
        users.MapPut("/{id:guid}/status", SetStatusAsync);
        users.MapPost("/{id:guid}/password", ResetPasswordAsync);
    }

    private static async Task<IResult> ListAsync(UserManager<AppUser> users, CancellationToken cancellationToken)
    {
        var ordered = await users.Users.OrderBy(user => user.UserName).ToListAsync(cancellationToken);
        return Results.Ok(ordered.Select(ToSummary));
    }

    private static async Task<IResult> CreateAsync(CreateUserRequest request, UserManager<AppUser> users)
    {
        var user = new AppUser
        {
            UserName = request.UserName,
            FullName = request.FullName,
            Email = request.Email,
            PhoneNumber = request.PhoneNumber,
        };

        var result = await users.CreateAsync(user, request.Password);
        return result.Succeeded
            ? Results.Created($"/api/users/{user.Id}", ToSummary(user))
            : ValidationProblem(result);
    }

    private static Task<IResult> UpdateAsync(Guid id, UpdateUserRequest request, UserManager<AppUser> users) =>
        WithUserAsync(id, users, async user =>
        {
            user.FullName = request.FullName;
            user.Email = request.Email;
            user.PhoneNumber = request.PhoneNumber;

            var result = await users.UpdateAsync(user);
            return result.Succeeded ? Results.Ok(ToSummary(user)) : ValidationProblem(result);
        });

    private static Task<IResult> SetStatusAsync(Guid id, SetUserStatusRequest request, UserManager<AppUser> users) =>
        WithUserAsync(id, users, async user =>
        {
            user.IsActive = request.IsActive;

            // A new security stamp makes every open session of this user fail its next validation.
            var result = await users.UpdateSecurityStampAsync(user);
            return result.Succeeded ? Results.Ok(ToSummary(user)) : ValidationProblem(result);
        });

    private static Task<IResult> ResetPasswordAsync(Guid id, ResetPasswordRequest request, UserManager<AppUser> users) =>
        WithUserAsync(id, users, async user =>
        {
            // The token route validates the new password before touching the old one and renews the
            // security stamp, which ends the user's open sessions.
            var token = await users.GeneratePasswordResetTokenAsync(user);
            var result = await users.ResetPasswordAsync(user, token, request.NewPassword);
            if (!result.Succeeded)
            {
                return ValidationProblem(result);
            }

            // An administrator handing out a new password also lifts a lockout.
            await users.SetLockoutEndDateAsync(user, null);
            await users.ResetAccessFailedCountAsync(user);
            return Results.NoContent();
        });

    private static async Task<IResult> WithUserAsync(Guid id, UserManager<AppUser> users, Func<AppUser, Task<IResult>> action)
    {
        var user = await users.FindByIdAsync(id.ToString());
        return user is null ? Results.NotFound() : await action(user);
    }

    private static IResult ValidationProblem(IdentityResult result) =>
        Results.ValidationProblem(result.Errors
            .GroupBy(error => error.Code)
            .ToDictionary(group => group.Key, group => group.Select(error => error.Description).ToArray()));

    private static UserSummary ToSummary(AppUser user) => new(
        user.Id, user.UserName!, user.FullName, user.Email, user.PhoneNumber, user.IsActive,
        user.CreatedAt, user.CreatedBy, user.UpdatedAt, user.UpdatedBy);
}
