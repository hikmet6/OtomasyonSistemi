using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;

namespace Otomasyon.Modules.Catalog.Writing;

/// <summary>Why a write was refused.</summary>
internal enum WriteStatus
{
    Invalid = 1,
    Conflict = 2,
    NotFound = 3,
    Forbidden = 4,
}

/// <summary>
/// A refused write, without HTTP: a field with its Turkish message (400), a conflict with another request (409), or
/// a record that does not exist (404), or a part the caller may not do (403). The endpoints turn it into the response with <see cref="ToHttp"/>.
/// </summary>
internal sealed record WriteError(WriteStatus Status, string? Field, string? Message)
{
    public static readonly WriteError NotFound = new(WriteStatus.NotFound, null, null);

    /// <summary>The attribute a refused base-code value belongs to, so the Excel import finds its column; no response carries it.</summary>
    public Guid? AttributeId { get; init; }

    public static WriteError Invalid(string field, string message) => new(WriteStatus.Invalid, field, message);

    public static WriteError Conflict(string message) => new(WriteStatus.Conflict, null, message);

    public static WriteError Forbidden(string message) => new(WriteStatus.Forbidden, null, message);

    public IResult ToHttp() => Status switch
    {
        WriteStatus.Invalid => ApiProblems.Validation(Field!, Message!),
        WriteStatus.Conflict => ApiProblems.Conflict(Message!),
        WriteStatus.Forbidden => ApiProblems.Forbidden(Message!),
        _ => Results.NotFound(),
    };
}

/// <summary>What a writer returns: the record it wrote, or why it did not write it.</summary>
internal readonly struct WriteResult<T>
    where T : class
{
    private WriteResult(T? value, WriteError? error)
    {
        Value = value;
        Error = error;
    }

    public T? Value { get; }

    public WriteError? Error { get; }

    public static implicit operator WriteResult<T>(T value) => new(value, null);

    public static implicit operator WriteResult<T>(WriteError error) => new(null, error);

    /// <summary>The response: <paramref name="ok"/> for the written record, otherwise the error's.</summary>
    public async Task<IResult> ToHttpAsync(Func<T, Task<IResult>> ok) => Error is { } error ? error.ToHttp() : await ok(Value!);

    public IResult ToHttp(Func<T, IResult> ok) => Error is { } error ? error.ToHttp() : ok(Value!);
}

/// <summary>Saving for the writers: a broken unique index named in the list is a field error, anything else is rethrown.</summary>
internal static class WriterSaves
{
    public static async Task<WriteError?> SaveUniqueAsync(DbContext db, CancellationToken cancellationToken, params ApiProblems.UniqueIndex[] indexes)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException exception) when (indexes.Any(i => SqlErrors.IsUniqueViolation(exception, i.Name)))
        {
            var index = indexes.First(i => SqlErrors.IsUniqueViolation(exception, i.Name));
            return WriteError.Invalid(index.Field, index.Message);
        }
    }
}
