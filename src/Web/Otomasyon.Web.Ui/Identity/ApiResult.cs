namespace Otomasyon.Web.Ui.Identity;

/// <summary>The outcome of a call that returns nothing: it worked, or the API explained why not in Turkish.</summary>
public class ApiResult
{
    public static readonly ApiResult Ok = new();

    public bool Succeeded => Errors.Count == 0;

    /// <summary>The messages to show the user; empty when the call worked.</summary>
    public IReadOnlyList<string> Errors { get; init; } = [];

    public string ErrorText => string.Join(" ", Errors);

    public static ApiResult Failed(IEnumerable<string> errors) => new() { Errors = [.. errors] };
}

/// <summary>The outcome of a call that returns a value; <see cref="Value"/> is set when it worked.</summary>
public sealed class ApiResult<T> : ApiResult
{
    public T? Value { get; init; }

    public static ApiResult<T> Success(T value) => new() { Value = value };

    public static new ApiResult<T> Failed(IEnumerable<string> errors) => new() { Errors = [.. errors] };
}
