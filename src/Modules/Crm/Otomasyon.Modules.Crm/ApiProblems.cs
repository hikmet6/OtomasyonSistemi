using Microsoft.AspNetCore.Http;

namespace Otomasyon.Modules.Crm;

/// <summary>The module's 400 and 409 responses, in the shapes the other modules use.</summary>
internal static class ApiProblems
{
    public static IResult Validation(CrmProblem problem) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [problem.Field] = [problem.Message] });

    /// <summary>A 409 for a save another request got in the way of.</summary>
    public static IResult Conflict(string message) =>
        Results.Problem(statusCode: StatusCodes.Status409Conflict, detail: message);
}
