using Microsoft.AspNetCore.Http;

namespace Otomasyon.Modules.Organization;

/// <summary>The module's 400 responses, in the standard validation-problem shape.</summary>
internal static class ApiProblems
{
    public static IResult Validation(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
}
