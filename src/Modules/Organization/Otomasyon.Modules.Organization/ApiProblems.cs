using Microsoft.AspNetCore.Http;

namespace Otomasyon.Modules.Organization;

/// <summary>The module's 400 and 409 responses, in the shapes the other modules use.</summary>
internal static class ApiProblems
{
    public static IResult Validation(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    /// <summary>A 409 for a save another request got in the way of.</summary>
    public static IResult Conflict(string message) =>
        Results.Problem(statusCode: StatusCodes.Status409Conflict, detail: message);
}
