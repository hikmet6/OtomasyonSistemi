using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Otomasyon.Modules.Inventory;

/// <summary>The module's error responses, in the shapes the other modules use.</summary>
internal static class ApiProblems
{
    public static IResult Validation(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    public static IResult Forbidden(string message) => Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: message);

    /// <summary>What the user may not do is one field of the form: the screen shows the message under it.</summary>
    public static IResult Forbidden(string message, string field) =>
        Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: message, extensions: new Dictionary<string, object?> { ["field"] = field });

    /// <summary>A 409 for a save another request got in the way of.</summary>
    public static IResult Conflict(string message) =>
        Results.Problem(statusCode: StatusCodes.Status409Conflict, detail: message);

    public const string NoBranchAccess = "Bu lokasyonun raflarına erişiminiz yok.";

    public const string NoBranchOperate = "Bu lokasyonda raf açma ve değiştirme yetkiniz yok.";

    /// <summary>Whether the save broke the named unique index.</summary>
    public static bool IsUniqueViolation(DbUpdateException exception, string index) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 } sql && sql.Message.Contains(index, StringComparison.Ordinal);
}
