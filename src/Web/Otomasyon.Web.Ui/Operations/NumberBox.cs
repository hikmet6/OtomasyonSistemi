using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor;
using MudBlazor.Utilities.Exceptions;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>
/// The box of a decimal number: a quantity, a price, a rate, a size. It is MudBlazor's own, but it reads what is typed with
/// <see cref="TypedNumber"/> and shows a number with a comma and no thousands separator. A text that is no number stays in the
/// box with its message, and <see cref="UnreadNumbers"/> keeps the page from saving meanwhile (T2-06, A-1). It has already
/// told its page "none", so it cannot see the page empty it: a page gives the box of a new form or another product a new
/// <c>@key</c>.
/// </summary>
public sealed class NumberBox : MudNumericField<decimal?>, IUnreadBox
{
    /// <summary>What the user has written; null once the box was left with a number, or the page put something in it.</summary>
    private string? typed;

    private decimal? given;

    [Inject]
    private UnreadNumbers Unread { get; set; } = default!;

    [CascadingParameter]
    internal IMudDialogInstance? Window { get; private set; }

    [CascadingParameter(Name = UnreadNumbers.Part)]
    private object? Part { get; set; }

    IMudDialogInstance? IUnreadBox.Window => Window;

    object? IUnreadBox.Part => Part;

    bool IUnreadBox.IsUnread => IsUnread;

    /// <summary>
    /// The text became unreadable, or readable again, and the value did not change with it: "abc" in an empty box says none
    /// before and after. For a page that shows an answer to its boxes (a filter).
    /// </summary>
    [Parameter]
    public EventCallback ReadabilityChanged { get; set; }

    /// <summary>A rate or a size: a single dot is always the decimal separator there, "48.125" is 48,125 (T2-06, A-4).</summary>
    [Parameter]
    public bool DotIsDecimal { get; set; }

    /// <summary>A number of days: the message of an unreadable text asks for a whole number. The page itself refuses a fraction.</summary>
    [Parameter]
    public bool WholeNumber { get; set; }

    /// <summary>The user cannot mend what stands in a box that is switched off, and its page does not use it.</summary>
    internal bool IsUnread => typed is not null && !Disabled && !IsReadable(typed);

    protected override IConverter<decimal?, string?> GetDefaultConverter() => new Converting(this);

    public override async Task SetParametersAsync(ParameterView parameters)
    {
        // A value that is new and not the box's own is the page's word ("Hepsi geldi"): it takes the typed text with it.
        var value = parameters.GetValueOrDefault(nameof(Value), given);
        var fromPage = value != given && value != ReadValue;
        given = value;
        if (fromPage && !IsReadable(typed))
        {
            await EmptyAsync();
        }
        else if (fromPage)
        {
            typed = null;
        }

        await base.SetParametersAsync(parameters);
    }

    protected override async Task SetTextAndUpdateValueAsync(string? text, bool updateValue = true)
    {
        var (before, wasReadable) = (ReadValue, IsReadable(typed));
        typed = text;
        Unread.Note(this);
        await base.SetTextAndUpdateValueAsync(text, updateValue);
        if (IsReadable(typed) != wasReadable && ReadValue == before)
        {
            await ReadabilityChanged.InvokeAsync();
        }
    }

    /// <summary>
    /// The library writes a new value back at every key, which would turn "1.5" on the way to "1.500" into "1,5". What the user
    /// is typing stays as it is while it says the value; the box shows how it was read when it is left.
    /// </summary>
    protected override Task UpdateTextPropertyAsync(bool updateValue) =>
        typed is { Length: > 0 } text && (TypedNumber.TryRead(text, out var read, DotIsDecimal) ? read : (decimal?)null) == ReadValue
            ? Task.CompletedTask
            : base.UpdateTextPropertyAsync(updateValue);

    protected override async Task OnBlurredAsync(FocusEventArgs obj)
    {
        await base.OnBlurredAsync(obj);
        if (IsReadable(typed))
        {
            typed = null;
            await UpdateTextPropertyAsync(updateValue: false);
        }
    }

    /// <summary>Takes out a text that is no number, and the message with it. It gave no value, so there is nothing to tell the page.</summary>
    private async Task EmptyAsync()
    {
        typed = null;
        await base.SetTextAndUpdateValueAsync(string.Empty, updateValue: true);
        await ValidateAsync();
        StateHasChanged();
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        Unread.Leave(this);
        await base.DisposeAsyncCore();
    }

    private static bool IsReadable(string? text) => string.IsNullOrWhiteSpace(text) || TypedNumber.TryRead(text, out _);

    private sealed class Converting(NumberBox box) : IReversibleConverter<decimal?, string?>
    {
        public string? Convert(decimal? input) => input?.ToString(box.GetFormat(), OperationTexts.Turkish);

        public decimal? ConvertBack(string? input) =>
            string.IsNullOrWhiteSpace(input) ? null
            : TypedNumber.TryRead(input, out var value, box.DotIsDecimal) ? value
            : throw new ConversionException(box.WholeNumber ? TypedNumber.NotAWholeNumberMessage : TypedNumber.NotANumberMessage);
    }
}
