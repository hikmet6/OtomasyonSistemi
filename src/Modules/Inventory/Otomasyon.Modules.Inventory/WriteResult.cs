using Microsoft.AspNetCore.Http;

namespace Otomasyon.Modules.Inventory;

internal enum WriteStatus
{
    Invalid = 1,
    NotFound = 2,
}

/// <summary>A refused write, without HTTP: a field with its Turkish message (400) or a record that does not exist (404).</summary>
internal sealed record WriteError(WriteStatus Status, string? Field, string? Message)
{
    public static readonly WriteError NotFound = new(WriteStatus.NotFound, null, null);

    public static WriteError Invalid(string field, string message) => new(WriteStatus.Invalid, field, message);

    public IResult ToHttp() => Status == WriteStatus.Invalid ? ApiProblems.Validation(Field!, Message!) : Results.NotFound();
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
}
