using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Web.Ui.Identity;

/// <summary>The outcome of a call that returns nothing: it worked, or the API explained why not in Turkish.</summary>
public class ApiResult
{
    public static readonly ApiResult Ok = new();

    public bool Succeeded => Errors.Count == 0;

    /// <summary>The messages to show the user; empty when the call worked.</summary>
    public IReadOnlyList<string> Errors { get; init; } = [];

    /// <summary>
    /// The same messages by the field the API named (<c>lines[0].quantity</c>, <c>partyId</c>), so a form puts each next to
    /// its box; empty when the API named none.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Fields { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>How much there is, when the API refused for lack of stock (the <c>available</c> of its answer).</summary>
    public decimal? Available { get; init; }

    /// <summary>
    /// The open orders that hold the goods, when the API refused because they are allocated (the <c>orders</c> of its
    /// answer, T2-03).
    /// </summary>
    public IReadOnlyList<AllocatedOrder> Orders { get; init; } = [];

    /// <summary>
    /// No answer came that says what was done: the connection failed, the call timed out, or the server or a gateway failed
    /// (a 5xx without the API's own reason), or what came cannot be read. The server may still have done the work, or be doing it. A page whose resend could do the work twice reads this.
    /// </summary>
    public bool NoAnswer { get; init; }

    /// <summary>
    /// The API refused with 403: the user may not do this, or not at this location. A panel that counts several things
    /// (Bekleyen İşler) leaves such a source out instead of showing it as broken.
    /// </summary>
    public bool Forbidden { get; init; }

    public string ErrorText => string.Join(" ", Errors);

    /// <summary>
    /// What happened, without what <see cref="ErrorText"/> advises to do: for a page that keeps what was sent and tells itself how to send
    /// it again. Loading the page anew, the advice after an unreadable answer, would throw that away with its key. The whole text when it
    /// advises nothing that could contradict.
    /// </summary>
    public string WhatHappened { get => field ?? ErrorText; init; }

    /// <summary>The messages of one field and of the fields under it (<c>lines[0]</c> takes <c>lines[0].quantity</c>).</summary>
    public IReadOnlyList<string> ErrorsOf(string field) =>
        [.. Fields.Where(f => f.Key == field || f.Key.StartsWith(field + ".", StringComparison.Ordinal)).SelectMany(f => f.Value)];

    public static ApiResult Failed(IEnumerable<string> errors) => new() { Errors = [.. errors] };

    public static ApiResult Failed(ApiResult failure) =>
        new() { Errors = failure.Errors, Fields = failure.Fields, Available = failure.Available, Orders = failure.Orders, WhatHappened = failure.WhatHappened, NoAnswer = failure.NoAnswer, Forbidden = failure.Forbidden };
}

/// <summary>The outcome of a call that returns a value; <see cref="Value"/> is set when it worked.</summary>
public sealed class ApiResult<T> : ApiResult
{
    public T? Value { get; init; }

    public static ApiResult<T> Success(T value) => new() { Value = value };

    public static new ApiResult<T> Failed(IEnumerable<string> errors) => new() { Errors = [.. errors] };

    public static new ApiResult<T> Failed(ApiResult failure) =>
        new() { Errors = failure.Errors, Fields = failure.Fields, Available = failure.Available, Orders = failure.Orders, WhatHappened = failure.WhatHappened, NoAnswer = failure.NoAnswer, Forbidden = failure.Forbidden };
}
