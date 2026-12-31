using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.Modules.Identity;

/// <summary>
/// Edits of a user, a role or a device that must not overwrite a colleague's. The save says what its window read, and that is
/// compared with what is stored now; a version of the row would not do, because a sign-in (also a failed one) and every request
/// of a device write these rows too. Comparing and saving are one step: the row of the user, role or device is taken first and
/// held to the end of the transaction, so of two saves at once the second compares with what the first left.
/// </summary>
internal static class AccessEdits
{
    private static readonly string AdministratorRole = IdentitySetup.AdministratorRole.ToUpperInvariant();

    public static Task<IResult> OfUserAsync(this IdentityModuleDbContext db, Guid id, Func<Task<IResult>> edit, CancellationToken cancellationToken) =>
        OneAtATimeAsync(db, UserRow(id), edit, cancellationToken);

    /// <summary>
    /// An edit that may leave the system without an administrator (roles, status, the work network): the row of the Yönetici role is
    /// taken as well, so of two administrators stepping down at once the second sees that it is the last one. Always the role first
    /// and then the user; whoever holds a user's row must not ask for the role's.
    /// </summary>
    public static Task<IResult> OfAdministratorsAsync(this IdentityModuleDbContext db, Guid id, Func<Task<IResult>> edit, CancellationToken cancellationToken) =>
        OneAtATimeAsync(db, UserRow(id), edit, cancellationToken,
            first: $"SELECT [Id] AS [Value] FROM [identity].[AspNetRoles] WITH (UPDLOCK, ROWLOCK) WHERE [NormalizedName] = {AdministratorRole}");

    public static Task<IResult> OfRoleAsync(this IdentityModuleDbContext db, Guid id, Func<Task<IResult>> edit, CancellationToken cancellationToken) =>
        OneAtATimeAsync(db, $"SELECT [Id] AS [Value] FROM [identity].[AspNetRoles] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {id}", edit, cancellationToken);

    public static Task<IResult> OfDeviceAsync(this IdentityModuleDbContext db, Guid id, Func<Task<IResult>> edit, CancellationToken cancellationToken) =>
        OneAtATimeAsync(db, $"SELECT [Id] AS [Value] FROM [identity].[RegisteredDevices] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {id}", edit, cancellationToken);

    /// <summary>Whether a set the window read is no longer the one stored; the order says nothing. Null: the save said nothing of it.</summary>
    public static bool Differs<T>(IEnumerable<T>? opened, IEnumerable<T> stored) => opened is not null && !stored.ToHashSet().SetEquals(opened);

    private static FormattableString UserRow(Guid id) =>
        $"SELECT [Id] AS [Value] FROM [identity].[AspNetUsers] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {id}";

    /// <summary>A refused edit is rolled back, so nothing of it stays when it had saved a part (a user's roles are taken and given apart).</summary>
    private static async Task<IResult> OneAtATimeAsync(
        IdentityModuleDbContext db, FormattableString row, Func<Task<IResult>> edit, CancellationToken cancellationToken, FormattableString? first = null)
    {
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (first is not null)
        {
            // Setup makes the role; without its row nothing would be held, so its absence is an error and not a pass.
            _ = (await db.Database.SqlQuery<Guid>(first).ToListAsync(cancellationToken)).Single();
        }

        if ((await db.Database.SqlQuery<Guid>(row).ToListAsync(cancellationToken)).Count == 0)
        {
            return Results.NotFound();
        }

        // The sign-in checks of this request may have read the row before it was taken.
        db.ChangeTracker.Clear();
        var result = await edit();
        if (result is IStatusCodeHttpResult { StatusCode: < StatusCodes.Status400BadRequest })
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }
}
