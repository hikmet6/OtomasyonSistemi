using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

namespace Otomasyon.Modules.Identity;

/// <summary>The module's 400 responses, in the standard validation-problem shape, and its 403 and 409 problems.</summary>
internal static class ApiProblems
{
    public static IResult Validation(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    public static IResult From(IdentityResult result) =>
        Results.ValidationProblem(result.Errors
            .GroupBy(error => error.Code)
            .ToDictionary(group => group.Key, group => group.Select(error => error.Description).ToArray()));

    /// <summary>A 409 for a save another person got in the way of.</summary>
    public static IResult Conflict(string message) =>
        Results.Problem(statusCode: StatusCodes.Status409Conflict, detail: message);

    /// <summary>A 403 whose title says in Turkish why, like the sign-in endpoint's refusals.</summary>
    public static IResult Forbidden(string message) =>
        Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: message);
}
