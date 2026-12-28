using MudBlazor;
using MudBlazor.Utilities.Exceptions;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>
/// The box of a decimal number: a quantity, a price, a rate, a size. It is MudBlazor's own, but it reads what is typed with
/// <see cref="TypedNumber"/> and shows a number with a comma and no thousands separator.
/// </summary>
public sealed class NumberBox : MudNumericField<decimal?>
{
    /// <summary>What the user has written so far; null once the box was left.</summary>
    private string? typed;

    protected override IConverter<decimal?, string?> GetDefaultConverter() => new Converting(this);

    protected override Task SetTextAndUpdateValueAsync(string? text, bool updateValue = true)
    {
        typed = text;
        return base.SetTextAndUpdateValueAsync(text, updateValue);
    }

    /// <summary>
    /// The library writes a new value back at every key, which would turn "1.5" on the way to "1.500" into "1,5". What the user
    /// is typing stays as it is while it says the value; the box shows how it was read when it is left.
    /// </summary>
    protected override Task UpdateTextPropertyAsync(bool updateValue) =>
        typed is { Length: > 0 } text && (TypedNumber.TryRead(text, out var read) ? read : (decimal?)null) == ReadValue
            ? Task.CompletedTask
            : base.UpdateTextPropertyAsync(updateValue);

    protected override async Task OnBlurredAsync(Microsoft.AspNetCore.Components.Web.FocusEventArgs obj)
    {
        await base.OnBlurredAsync(obj);
        typed = null;
        await UpdateTextPropertyAsync(updateValue: false);
    }

    private sealed class Converting(NumberBox box) : IReversibleConverter<decimal?, string?>
    {
        public string? Convert(decimal? input) => input?.ToString(box.GetFormat(), OperationTexts.Turkish);

        public decimal? ConvertBack(string? input) =>
            string.IsNullOrEmpty(input) ? null : TypedNumber.TryRead(input, out var value) ? value : throw new ConversionException(TypedNumber.NotANumberMessage);
    }
}
