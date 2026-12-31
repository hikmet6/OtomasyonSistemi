using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Otomasyon.Infrastructure.Persistence;

/// <summary>
/// The SQL Server errors a save can meet when another request got in between its check and its write. The name of an index
/// or a constraint is looked for in the error's text, so a name also stands for every one that begins with it. A save that
/// names none takes any violation for the one it expects.
/// </summary>
public static class SqlErrors
{
    /// <summary>A row with the same key is there already: 2601 is a unique index, 2627 a primary key or a unique constraint.</summary>
    public static bool IsUniqueViolation(SqlException exception) => exception.Number is 2601 or 2627;

    /// <summary>Whether the save broke a unique index or key; with <paramref name="index"/>, that one.</summary>
    public static bool IsUniqueViolation(DbUpdateException exception, string? index = null) =>
        exception.InnerException is SqlException sql && IsUniqueViolation(sql) && Names(sql, index);

    /// <summary>
    /// Whether the save broke a foreign key; with <paramref name="constraint"/>, that one: another request deleted a row the
    /// save points to, or pointed a row at the one it deletes, between the check and the save.
    /// </summary>
    public static bool IsForeignKeyViolation(DbUpdateException exception, string? constraint = null) =>
        exception.InnerException is SqlException { Number: 547 } sql && Names(sql, constraint);

    private static bool Names(SqlException exception, string? name) =>
        name is null || exception.Message.Contains(name, StringComparison.Ordinal);
}
